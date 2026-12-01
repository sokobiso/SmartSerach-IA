using SmartSearchAI.Application;
using SmartSearchAI.Domain;
namespace SmartSearchAI.UnitTests;
public class SearchTests {
    [Fact]
    public void NormalizesAndFiltersUrls() {
        var results = SearchNormalizer.Normalize([
            new(0,"Low","https://example.com/#one","A","a",1),
            new(0,"High","https://example.com/#two","B","b",2),
            new(0,"Invalid","javascript:alert(1)","","a",9)],10);
        var item = Assert.Single(results);
        Assert.Equal("Low",item.Title);
        Assert.Equal(1,item.Id);
    }
    [Fact]
    public void PromptBoundsSnippet() {
        var prompt = new PromptBuilder().Build("Question", [new(1,"Title","https://example.com",new string('x',2000),"test",1)]);
        Assert.Contains(new string('x',800),prompt);
        Assert.DoesNotContain(new string('x',801),prompt);
        Assert.True(prompt.IndexOf("sources", StringComparison.Ordinal) < prompt.LastIndexOf("question", StringComparison.Ordinal));
        Assert.EndsWith("\"question\":\"Question\"}", prompt);
    }

    [Fact]
    public void RepairsBraveRedirectsBeforeTakingFirstResults() {
        var results = SearchNormalizer.Normalize([
            new(0, "Premier", "http:///go/v1/first", "", "brave", 1),
            new(0, "Deuxième", "http:///go/v1/second", "", "brave", 1),
            new(0, "Reddit", "https://reddit.com/r/test", "", "brave", 100)
        ], 10);

        Assert.Equal(["Premier", "Deuxième", "Reddit"], results.Select(item => item.Title));
        Assert.StartsWith("https://search.brave.com/go/v1/", results[0].Url);
        Assert.StartsWith("https://search.brave.com/go/v1/", results[1].Url);
    }

    [Fact]
    public void KeepsOnlyFirstFiveResults() {
        var results = SearchNormalizer.Normalize([
            new(0, "A1", "https://a.example/1", "", "google", 5),
            new(0, "A2", "https://a.example/2", "", "google", 4),
            new(0, "A3", "https://a.example/3", "", "google", 3),
            new(0, "B1", "https://b.example/1", "", "bing", 2),
            new(0, "B2", "https://b.example/2", "", "bing", 1)
        ], 20);

        Assert.Equal(5, results.Count);
        Assert.Equal(["A1", "A2", "A3", "B1", "B2"], results.Select(item => item.Title));
    }

    [Fact]
    public void PreservesOriginalEngineOrder() {
        var results = SearchNormalizer.Normalize([
            new(0, "Bing", "https://bing.example/", "", "bing", 100),
            new(0, "Brave", "https://brave.example/", "", "brave", 1)
        ], 20);

        Assert.Equal("bing", results[0].Engine);
    }

    [Fact]
    public void OrdersAllowedResultsOnlyByScore() {
        var results = SearchNormalizer.Normalize([
            new(0, "Vidéo", "https://youtube.com/watch?v=test", "", "brave", 100),
            new(0, "Discussion", "https://reddit.com/r/dotnet/test", "", "brave", 90),
            new(0, "Documentation .NET", "https://learn.microsoft.com/dotnet/", "", "bing", 1)
        ], 20);

        Assert.Equal("Discussion", results[0].Title);
        Assert.Equal("Documentation .NET", results[1].Title);
    }

    [Fact]
    public void ExcludesYouTubeResults() {
        var results = SearchNormalizer.Normalize([
            new(0, "YouTube", "https://www.youtube.com/watch?v=test", "", "brave", 100),
            new(0, "Article", "https://example.com/article", "", "brave", 1)
        ], 20);

        Assert.Single(results);
        Assert.Equal("Article", results[0].Title);
    }

    [Fact]
    public async Task ReusesConversationAndIncludesHistoryInPrompt() {
        var llm = new RecordingLlmService();
        var store = new FakeConversationStore();
        var service = new ChatService(new FakeSearchProvider(), llm, new PromptBuilder(), store, new FakeWebContentService());

        var first = await service.AskAsync(new("Première question"), default);
        var second = await service.AskAsync(new("Question suivante", ConversationId: first.ConversationId), default);

        Assert.Equal(first.ConversationId, second.ConversationId);
        Assert.Equal(2, second.History.Count);
        Assert.Contains("Première question", llm.Prompts[^1]);
        Assert.Contains(first.Answer, llm.Prompts[^1]);
        Assert.Contains("Question suivante", llm.Prompts[^1]);
    }

    [Fact]
    public async Task SendsOnlyCorrectedUserTextToSearchProvider() {
        var search = new FakeSearchProvider();
        var llm = new CorrectingLlmService();
        var service = new ChatService(search, llm, new PromptBuilder(), new FakeConversationStore(), new FakeWebContentService());

        await service.AskAsync(new("picaso"), default);

        Assert.Equal("Picasso", search.LastQuery);
        Assert.Contains("Picasso", llm.Requests[^1].Prompt);
        Assert.DoesNotContain("picaso", llm.Requests[^1].Prompt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ResolvesFollowUpQuestionFromConversationContext() {
        var search = new FakeSearchProvider();
        var llm = new ContextualCorrectionLlmService();
        var store = new FakeConversationStore();
        var service = new ChatService(search, llm, new PromptBuilder(), store, new FakeWebContentService());

        var first = await service.AskAsync(new("bigbang ?"), default);
        await service.AskAsync(new("plus de detail", ConversationId: first.ConversationId), default);

        Assert.Equal("Big Bang — plus de détails", search.LastQuery);
        Assert.Contains("Big Bang — plus de détails", llm.AnswerPrompts[^1]);
    }

    [Fact]
    public async Task CopiesCleanPageChunkIntoSearchResultContent() {
        var service = new ChatService(new ResultSearchProvider(), new RecordingLlmService(), new PromptBuilder(), new FakeConversationStore(), new ResultWebContentService());

        var response = await service.AskAsync(new("Big Bang"), default);

        Assert.Equal("Texte propre extrait de la page.", Assert.Single(response.Sources).Content);
    }

    [Fact]
    public async Task CleansMarkdownAndSourcesFromAnswer() {
        var service = new ChatService(new FakeSearchProvider(), new FormattedAnswerLlmService(), new PromptBuilder(), new FakeConversationStore(), new FakeWebContentService());

        var response = await service.AskAsync(new("Question", ChatMode.Local), default);

        Assert.Equal("Premier paragraphe.\n\nDeuxième paragraphe.", response.Answer);
        Assert.DoesNotContain("Sources", response.Answer);
        Assert.DoesNotContain("**", response.Answer);
    }

    [Fact]
    public async Task LimitsDefaultAnswerButAllowsRequestedDetails() {
        var service = new ChatService(new FakeSearchProvider(), new LongAnswerLlmService(), new PromptBuilder(), new FakeConversationStore(), new FakeWebContentService());

        var summary = await service.AskAsync(new("Résume le sujet", ChatMode.Local), default);
        var detailed = await service.AskAsync(new("Explique en détail", ChatMode.Local), default);

        Assert.True(summary.Answer.Length <= 200);
        Assert.EndsWith("...", summary.Answer);
        Assert.True(detailed.Answer.Length > 200);
    }

    [Fact]
    public async Task UsesLlmKnowledgeFirstAndFallsBackWhenUncertain() {
        var knownSearch = new FakeSearchProvider();
        var knownService = new ChatService(knownSearch, new KnowledgeFirstLlmService(), new PromptBuilder(), new FakeConversationStore(), new FakeWebContentService());
        var known = await knownService.AskAsync(new("Question connue"), default);

        var unknownSearch = new FakeSearchProvider();
        var unknownService = new ChatService(unknownSearch, new RecordingLlmService(), new PromptBuilder(), new FakeConversationStore(), new FakeWebContentService());
        var unknown = await unknownService.AskAsync(new("Question inconnue"), default);

        Assert.Equal("Réponse connue", known.Answer);
        Assert.Equal(0, knownSearch.RequestCount);
        Assert.Equal("Je n’ai pas trouvé suffisamment d’informations fiables pour répondre.", unknown.Answer);
        Assert.Equal(1, unknownSearch.RequestCount);
    }

    private sealed class FakeSearchProvider : ISearchProvider {
        public string? LastQuery { get; private set; }
        public int RequestCount { get; private set; }
        public Task<SearchResponse> SearchAsync(SearchRequest request, CancellationToken ct) {
            RequestCount++;
            LastQuery = request.Query;
            return Task.FromResult(new SearchResponse([], "{}", 0, []));
        }
    }

    private sealed class FakeWebContentService : IWebContentService {
        public Task<IReadOnlyList<WebChunk>> GetRelevantChunksAsync(IReadOnlyList<SearchResult> sources, string question, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<WebChunk>>([]);
    }

    private sealed class ResultSearchProvider : ISearchProvider {
        public Task<SearchResponse> SearchAsync(SearchRequest request, CancellationToken ct) =>
            Task.FromResult(new SearchResponse([new(1, "Big Bang", "https://example.com/big-bang", "Extrait moteur", "test", 1)], "{}", 0, []));
    }

    private sealed class ResultWebContentService : IWebContentService {
        public Task<IReadOnlyList<WebChunk>> GetRelevantChunksAsync(IReadOnlyList<SearchResult> sources, string question, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<WebChunk>>([new(1, "https://example.com/big-bang", "Texte propre extrait de la page.", 1)]);
    }

    private sealed class RecordingLlmService : ILlmService {
        public List<string> Prompts { get; } = [];
        public Task<LlmResponse> GenerateAsync(LlmRequest request, CancellationToken ct) {
            if (request.System.StartsWith("Corrige les fautes", StringComparison.Ordinal)) {
                var corrected = request.Prompt;
                if (request.Prompt.StartsWith('{')) {
                    using var document = System.Text.Json.JsonDocument.Parse(request.Prompt);
                    corrected = document.RootElement.GetProperty("currentQuestion").GetString() ?? request.Prompt;
                }
                return Task.FromResult(new LlmResponse(corrected, 0, 0, 0));
            }
            if (request.System.Contains("WEB_SEARCH_REQUIRED", StringComparison.Ordinal))
                return Task.FromResult(new LlmResponse("WEB_SEARCH_REQUIRED", 0, 0, 0));
            Prompts.Add(request.Prompt);
            return Task.FromResult(new LlmResponse($"Réponse {Prompts.Count}", 0, 0, 0));
        }
        public Task<string[]> ModelsAsync(CancellationToken ct) => Task.FromResult(Array.Empty<string>());
    }

    private sealed class CorrectingLlmService : ILlmService {
        public List<LlmRequest> Requests { get; } = [];
        public Task<LlmResponse> GenerateAsync(LlmRequest request, CancellationToken ct) {
            Requests.Add(request);
            var response = request.System.StartsWith("Corrige les fautes", StringComparison.Ordinal)
                ? "Picasso"
                : request.System.Contains("WEB_SEARCH_REQUIRED", StringComparison.Ordinal) ? "WEB_SEARCH_REQUIRED" : "Réponse";
            return Task.FromResult(new LlmResponse(response, 0, 0, 0));
        }
        public Task<string[]> ModelsAsync(CancellationToken ct) => Task.FromResult(Array.Empty<string>());
    }
    private sealed class ContextualCorrectionLlmService : ILlmService {
        private int correctionCalls;
        public List<string> AnswerPrompts { get; } = [];
        public Task<LlmResponse> GenerateAsync(LlmRequest request, CancellationToken ct) {
            if (request.System.StartsWith("Corrige les fautes", StringComparison.Ordinal)) {
                correctionCalls++;
                return Task.FromResult(new LlmResponse(correctionCalls == 1 ? "Big Bang ?" : "Big Bang — plus de détails", 0, 0, 0));
            }
            if (request.System.Contains("WEB_SEARCH_REQUIRED", StringComparison.Ordinal))
                return Task.FromResult(new LlmResponse("WEB_SEARCH_REQUIRED", 0, 0, 0));
            AnswerPrompts.Add(request.Prompt);
            return Task.FromResult(new LlmResponse("Réponse", 0, 0, 0));
        }
        public Task<string[]> ModelsAsync(CancellationToken ct) => Task.FromResult(Array.Empty<string>());
    }
    private sealed class FormattedAnswerLlmService : ILlmService {
        public Task<LlmResponse> GenerateAsync(LlmRequest request, CancellationToken ct) =>
            Task.FromResult(new LlmResponse("## Réponse\n\n**Premier paragraphe.**\n\n- Deuxième paragraphe. [1]\n\nSources:\n- https://example.com", 0, 0, 0));
        public Task<string[]> ModelsAsync(CancellationToken ct) => Task.FromResult(Array.Empty<string>());
    }
    private sealed class LongAnswerLlmService : ILlmService {
        public Task<LlmResponse> GenerateAsync(LlmRequest request, CancellationToken ct) =>
            Task.FromResult(new LlmResponse(string.Join(' ', Enumerable.Repeat("explication", 40)), 0, 0, 0));
        public Task<string[]> ModelsAsync(CancellationToken ct) => Task.FromResult(Array.Empty<string>());
    }
    private sealed class KnowledgeFirstLlmService : ILlmService {
        public Task<LlmResponse> GenerateAsync(LlmRequest request, CancellationToken ct) {
            var response = request.System.StartsWith("Corrige les fautes", StringComparison.Ordinal)
                ? request.Prompt
                : request.System.Contains("WEB_SEARCH_REQUIRED", StringComparison.Ordinal) ? "Réponse connue" : "Réponse finale";
            return Task.FromResult(new LlmResponse(response, 0, 0, 0));
        }
        public Task<string[]> ModelsAsync(CancellationToken ct) => Task.FromResult(Array.Empty<string>());
    }

    private sealed class FakeConversationStore : IConversationStore {
        private readonly Dictionary<Guid, List<ConversationTurn>> conversations = [];
        public Task<IReadOnlyList<ConversationTurn>> GetAsync(Guid conversationId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ConversationTurn>>(conversations.TryGetValue(conversationId, out var turns) ? turns.ToArray() : []);
        public Task<IReadOnlyList<ConversationSummary>> ListAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ConversationSummary>>([]);
        public Task<ConversationDetails?> FindAsync(Guid conversationId, CancellationToken ct) =>
            Task.FromResult<ConversationDetails?>(null);
        public Task<CachedSearch?> FindRelevantSearchAsync(Guid conversationId, string query, ChatMode mode, CancellationToken ct) =>
            Task.FromResult<CachedSearch?>(null);
        public Task SaveSearchAsync(Guid conversationId, CachedSearch search, CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<ConversationTurn>> AppendAsync(Guid conversationId, ConversationTurn turn, CancellationToken ct) {
            if (!conversations.TryGetValue(conversationId, out var turns)) conversations[conversationId] = turns = [];
            turns.Add(turn);
            return Task.FromResult<IReadOnlyList<ConversationTurn>>(turns.ToArray());
        }
        public Task RemoveAsync(Guid conversationId, CancellationToken ct) {
            conversations.Remove(conversationId);
            return Task.CompletedTask;
        }
    }
}
