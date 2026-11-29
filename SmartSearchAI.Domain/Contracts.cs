namespace SmartSearchAI.Domain;
public record SearchRequest(string Query, string Language = "fr", string[]? Engines = null, int Limit = 10, string? TimeRange = null, int SafeSearch = 1);
public record SearchResult(int Id, string Title, string Url, string Content, string Engine, double Score, DateTimeOffset? PublishedDate = null, DateTimeOffset? RetrievedAt = null);
public record SearchResponse(IReadOnlyList<SearchResult> Results, string RawJson, double ElapsedMs, string[] Warnings);
public record LlmRequest(string Prompt, string Model = "qwen2.5:7b", string System = "Réponds avec précision.", double Temperature = 0.2, int ContextSize = 8192, string KeepAlive = "-1");
public record LlmResponse(string Answer, int PromptTokens, int AnswerTokens, double ElapsedMs);
public enum ChatMode { Local, Web }
public record ChatRequest(string Question, ChatMode Mode = ChatMode.Local, string Model = "qwen2.5:7b", string[]? Engines = null);
public record ChatResponse(string Answer, IReadOnlyList<SearchResult> Sources, string? SearchQuery, double ElapsedMs);
