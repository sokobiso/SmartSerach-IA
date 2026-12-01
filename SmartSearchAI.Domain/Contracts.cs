namespace SmartSearchAI.Domain;
public record SearchRequest(string Query, string Language = "fr", string[]? Engines = null, int Limit = 10, string? TimeRange = null, int SafeSearch = 1);
public record SearchResult(int Id, string Title, string Url, string Content, string Engine, double Score, DateTimeOffset? PublishedDate = null, DateTimeOffset? RetrievedAt = null);
public record SearchResponse(IReadOnlyList<SearchResult> Results, string RawJson, double ElapsedMs, string[] Warnings);
public record LlmRequest(string Prompt, string Model = "qwen2.5:3b", string System = "Réponds avec précision.", double Temperature = 0.2, int ContextSize = 4096, string KeepAlive = "5m");
public record LlmResponse(string Answer, int PromptTokens, int AnswerTokens, double ElapsedMs);
public enum ChatMode { Local, Web }
public record ConversationTurn(string Question, string Answer, DateTimeOffset CreatedAt);
public record ConversationSummary(Guid Id, string Title, DateTimeOffset UpdatedAt, int TurnCount);
public record ConversationDetails(Guid Id, string Title, IReadOnlyList<ConversationTurn> History);
public record CachedSearch(string Query, IReadOnlyList<SearchResult> Results, DateTimeOffset CachedAt, ChatMode Mode = ChatMode.Web);
public record WebChunk(int SourceId, string Url, string Text, double Relevance);
public record ChatRequest(string Question, ChatMode Mode = ChatMode.Web, string Model = "qwen2.5:3b", string[]? Engines = null, Guid? ConversationId = null, IReadOnlyList<ConversationTurn>? History = null);
public record ChatResponse(Guid ConversationId, string Answer, IReadOnlyList<SearchResult> Sources, string? SearchQuery, bool SearchCacheHit, double ElapsedMs, IReadOnlyList<ConversationTurn> History);
