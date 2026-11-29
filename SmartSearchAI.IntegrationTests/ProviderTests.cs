using System.Net;
using SmartSearchAI.Infrastructure;
using SmartSearchAI.Domain;
namespace SmartSearchAI.IntegrationTests;
public class ProviderTests {
    [Fact]
    public async Task ParsesSearchResponse() {
        using var http = new HttpClient(new FakeHandler("""{"results":[{"title":"Example","url":"https://example.com","content":"text","engine":"wiki","score":2}],"unresponsive_engines":[]}""")) { BaseAddress = new("http://localhost:8080/") };
        var result = await new SearXngSearchProvider(http).SearchAsync(new("test"),default);
        Assert.Equal("Example",Assert.Single(result.Results).Title);
    }
    [Fact]
    public async Task ParsesOllamaResponse() {
        using var http = new HttpClient(new FakeHandler("""{"message":{"content":"Bonjour"},"prompt_eval_count":5,"eval_count":3}""")) { BaseAddress = new("http://localhost:11434/") };
        var result = await new OllamaService(http).GenerateAsync(new("test"),default);
        Assert.Equal("Bonjour",result.Answer);
        Assert.Equal(3,result.AnswerTokens);
    }
    [Theory]
    [InlineData("-1", "-1")]
    [InlineData("0", "0")]
    [InlineData("300", "300")]
    [InlineData("30m", "\"30m\"")]
    public async Task SerializesKeepAliveCorrectly(string input, string expected) {
        var handler = new FakeHandler("""{"message":{"content":"OK"}}""");
        using var http = new HttpClient(handler) { BaseAddress = new("http://localhost:11434/") };
        await new OllamaService(http).GenerateAsync(new("test", KeepAlive: input), default);
        using var json = System.Text.Json.JsonDocument.Parse(handler.RequestBody!);
        Assert.Equal(expected, json.RootElement.GetProperty("keep_alive").GetRawText());
    }
    [Fact]
    public async Task IncludesOllamaErrorMessage() {
        using var http = new HttpClient(new FakeHandler("""{"error":"invalid duration"}""", HttpStatusCode.BadRequest)) { BaseAddress = new("http://localhost:11434/") };
        var ex = await Assert.ThrowsAsync<OllamaRequestException>(() => new OllamaService(http).GenerateAsync(new("test"), default));
        Assert.Contains("invalid duration", ex.Message);
        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
    }
    private sealed class FakeHandler(string json, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler {
        public string? RequestBody { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            if (request.Content is not null) RequestBody = await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(json,System.Text.Encoding.UTF8,"application/json") };
        }
    }
}
