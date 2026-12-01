using SmartSearchAI.Application;
using SmartSearchAI.Domain;
using SmartSearchAI.Infrastructure;
using Microsoft.AspNetCore.HttpOverrides;
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.Configure<ForwardedHeadersOptions>(options =>
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);
builder.Services.AddHttpClient<ISearchProvider, SearXngSearchProvider>(c => { c.BaseAddress = new Uri(builder.Configuration["SearXng:Url"] ?? "http://localhost:8087/"); c.Timeout = TimeSpan.FromSeconds(30); });
builder.Services.AddHttpClient<ILlmService, OllamaService>(c => { c.BaseAddress = new Uri(builder.Configuration["Ollama:Url"] ?? "http://localhost:11434/"); c.Timeout = TimeSpan.FromMinutes(5); });
builder.Services.AddHttpClient<IWebContentService, SafeWebContentService>(c => { c.Timeout = TimeSpan.FromSeconds(25); c.DefaultRequestHeaders.UserAgent.ParseAdd("SmartSearchAI/1.0"); })
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, AutomaticDecompression = System.Net.DecompressionMethods.All });
builder.Services.AddSingleton<IPromptBuilder, PromptBuilder>();
builder.Services.AddSingleton<IConversationStore, InMemoryConversationStore>();
builder.Services.AddScoped<ChatService>();
var app = builder.Build();
app.UseForwardedHeaders();
app.UseExceptionHandler();
app.Use(async (context, next) =>
{
    try { await next(context); }
    catch (OllamaRequestException ex) when (!context.Response.HasStarted)
    {
        var status = ex.StatusCode == System.Net.HttpStatusCode.BadRequest ? 400 : 502;
        await Results.Problem(title: "Erreur Ollama", detail: ex.Message, statusCode: status).ExecuteAsync(context);
    }
    catch (TaskCanceledException) when (!context.RequestAborted.IsCancellationRequested && !context.Response.HasStarted)
    {
        await Results.Problem(
            title: "Délai Ollama dépassé",
            detail: "Le modèle n'a pas terminé sa réponse dans le délai maximal de 5 minutes. Utilisez un modèle plus léger ou davantage de puissance de calcul.",
            statusCode: StatusCodes.Status504GatewayTimeout).ExecuteAsync(context);
    }
});
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapGet("/api/models", (ILlmService s, CancellationToken ct) => s.ModelsAsync(ct));
app.MapPost("/api/search", async (SearchRequest r, ISearchProvider s, CancellationToken ct) => string.IsNullOrWhiteSpace(r.Query) || r.Query.Length > 1000 || r.Limit is < 1 or > 20 ? Results.BadRequest("Requête invalide.") : Results.Ok(await s.SearchAsync(r,ct)));
app.MapPost("/api/ollama", async (LlmRequest r, ILlmService s, CancellationToken ct) => string.IsNullOrWhiteSpace(r.Prompt) || r.Prompt.Length > 16000 || r.ContextSize is < 1024 or > 32768 || r.Temperature is < 0 or > 2 ? Results.BadRequest("Prompt invalide.") : Results.Ok(await s.GenerateAsync(r,ct)));
app.MapPost("/api/chat", async (ChatRequest r, ChatService s, CancellationToken ct) => string.IsNullOrWhiteSpace(r.Question) || r.Question.Length > 4000 || !Enum.IsDefined(r.Mode) ? Results.BadRequest("Question invalide.") : Results.Ok(await s.AskAsync(r,ct)));
app.MapGet("/api/conversations", (IConversationStore store, CancellationToken ct) => store.ListAsync(ct));
app.MapGet("/api/conversations/{id:guid}", async (Guid id, IConversationStore store, CancellationToken ct) => await store.FindAsync(id, ct) is { } conversation ? Results.Ok(conversation) : Results.NotFound());
app.MapDelete("/api/conversations/{id:guid}", async (Guid id, IConversationStore store, CancellationToken ct) => { await store.RemoveAsync(id, ct); return Results.NoContent(); });
app.Run();
