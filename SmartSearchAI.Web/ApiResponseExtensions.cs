using System.Text.Json;

namespace SmartSearchAI.Web;

public static class ApiResponseExtensions
{
    public static async Task EnsureApiSuccessAsync(this HttpResponseMessage response, CancellationToken ct = default)
    {
        if (response.IsSuccessStatusCode) return;
        var detail = $"HTTP {(int)response.StatusCode} ({response.ReasonPhrase})";
        try
        {
            using var json = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: ct);
            if (json?.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("detail", out var value) && value.ValueKind == JsonValueKind.String)
                detail = value.GetString() ?? detail;
        }
        catch (JsonException) { }
        catch (NotSupportedException) { }
        throw new HttpRequestException(detail, null, response.StatusCode);
    }
}
