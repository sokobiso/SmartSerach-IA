using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using SmartSearchAI.Application;
using SmartSearchAI.Domain;
namespace SmartSearchAI.Infrastructure;
public sealed class SearXngSearchProvider(HttpClient client) : ISearchProvider {
    public async Task<SearchResponse> SearchAsync(SearchRequest request, CancellationToken ct) {
        var timer = Stopwatch.StartNew();
        var path = $"search?format=json&q={Uri.EscapeDataString(request.Query)}&language={Uri.EscapeDataString(request.Language)}&safesearch={Math.Clamp(request.SafeSearch, 0, 2)}";
        if (request.TimeRange is "day" or "month" or "year") path += "&time_range=" + request.TimeRange;
        if (request.Engines is { Length: > 0 }) path += "&engines=" + Uri.EscapeDataString(string.Join(",", request.Engines));
        using var response = await client.GetAsync(path, ct);
        response.EnsureSuccessStatusCode();
        var raw = await response.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(raw);
        var results = new List<SearchResult>();
        string Field(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        foreach (var e in doc.RootElement.GetProperty("results").EnumerateArray())
            results.Add(new(0, Field(e,"title"), Field(e,"url"), Field(e,"content"), Field(e,"engine"), e.TryGetProperty("score", out var score) && score.TryGetDouble(out var value) ? value : 0, DateTimeOffset.TryParse(Field(e,"publishedDate"), out var date) ? date : null, DateTimeOffset.UtcNow));
        var warnings = doc.RootElement.TryGetProperty("unresponsive_engines", out var errors) && errors.ValueKind == JsonValueKind.Array ? errors.EnumerateArray().Select(e => e.ToString()).ToArray() : [];
        return new(SearchNormalizer.Normalize(results,request.Limit), raw, timer.Elapsed.TotalMilliseconds, warnings);
    }
}
public sealed class OllamaService(HttpClient client) : ILlmService {
    public async Task<string[]> ModelsAsync(CancellationToken ct) {
        using var doc = await client.GetFromJsonAsync<JsonDocument>("api/tags", ct) ?? throw new InvalidOperationException("Réponse Ollama vide.");
        return doc.RootElement.GetProperty("models").EnumerateArray().Select(e => e.GetProperty("name").GetString()!).ToArray();
    }
    public async Task<LlmResponse> GenerateAsync(LlmRequest request, CancellationToken ct) {
        var timer = Stopwatch.StartNew();
        var keepAliveText = request.KeepAlive?.Trim() ?? "-1";
        if (keepAliveText.Length == 0) keepAliveText = "-1";
        object keepAlive = long.TryParse(keepAliveText, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var seconds) ? seconds : keepAliveText;
        using var response = await client.PostAsJsonAsync("api/chat", new { model = request.Model, messages = new[] { new { role = "system", content = request.System }, new { role = "user", content = request.Prompt } }, stream = false, keep_alive = keepAlive, options = new { temperature = request.Temperature, num_ctx = request.ContextSize } }, ct);
        if (!response.IsSuccessStatusCode)
        {
            var detail = $"Ollama HTTP {(int)response.StatusCode}";
            try
            {
                using var error = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: ct);
                if (error?.RootElement.ValueKind == JsonValueKind.Object && error.RootElement.TryGetProperty("error", out var message) && message.ValueKind == JsonValueKind.String)
                    detail += ": " + message.GetString();
            }
            catch (JsonException) { }
            catch (NotSupportedException) { }
            throw new OllamaRequestException(detail, response.StatusCode);
        }
        using var doc = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: ct) ?? throw new InvalidOperationException("Réponse Ollama vide.");
        var root = doc.RootElement;
        int Count(string name) => root.TryGetProperty(name, out var v) && v.TryGetInt32(out var n) ? n : 0;
        return new(root.GetProperty("message").GetProperty("content").GetString() ?? "", Count("prompt_eval_count"), Count("eval_count"), timer.Elapsed.TotalMilliseconds);
    }
}
public sealed class OllamaRequestException(string message, System.Net.HttpStatusCode statusCode)
    : HttpRequestException(message, null, statusCode);
