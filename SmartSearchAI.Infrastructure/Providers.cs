using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using System.Net;
using System.Net.Sockets;
using System.Text;
using SmartSearchAI.Application;
using SmartSearchAI.Domain;
namespace SmartSearchAI.Infrastructure;
public sealed class InMemoryConversationStore : IConversationStore {
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan SearchLifetime = TimeSpan.FromMinutes(15);
    private const int MaxTurns = 12;
    private const int MaxSearches = 6;
    private const int MaxConversations = 1000;
    private readonly ConcurrentDictionary<Guid, CacheEntry> cache = new();

    public Task<IReadOnlyList<ConversationTurn>> GetAsync(Guid conversationId, CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        CleanupExpired();
        if (!cache.TryGetValue(conversationId, out var entry))
            return Task.FromResult<IReadOnlyList<ConversationTurn>>([]);
        lock (entry.Sync) {
            entry.ExpiresAt = DateTimeOffset.UtcNow.Add(Lifetime);
            return Task.FromResult<IReadOnlyList<ConversationTurn>>(entry.Turns.ToArray());
        }
    }

    public Task<IReadOnlyList<ConversationSummary>> ListAsync(CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        CleanupExpired();
        var items = cache.Select(item => {
            lock (item.Value.Sync)
                return new ConversationSummary(item.Key, item.Value.Title, item.Value.UpdatedAt, item.Value.Turns.Count);
        }).OrderByDescending(item => item.UpdatedAt).ToArray();
        return Task.FromResult<IReadOnlyList<ConversationSummary>>(items);
    }

    public Task<ConversationDetails?> FindAsync(Guid conversationId, CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        CleanupExpired();
        if (!cache.TryGetValue(conversationId, out var entry))
            return Task.FromResult<ConversationDetails?>(null);
        lock (entry.Sync) {
            entry.ExpiresAt = DateTimeOffset.UtcNow.Add(Lifetime);
            return Task.FromResult<ConversationDetails?>(new(conversationId, entry.Title, entry.Turns.ToArray()));
        }
    }

    public Task<CachedSearch?> FindRelevantSearchAsync(Guid conversationId, string query, ChatMode mode, CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        if (!cache.TryGetValue(conversationId, out var entry))
            return Task.FromResult<CachedSearch?>(null);
        lock (entry.Sync) {
            var minimumDate = DateTimeOffset.UtcNow.Subtract(SearchLifetime);
            entry.Searches.RemoveAll(search => search.CachedAt < minimumDate);
            var normalizedQuery = NormalizeCacheQuery(query);
            var match = entry.Searches
                .Where(search => search.Mode == mode && NormalizeCacheQuery(search.Query) == normalizedQuery)
                .OrderByDescending(search => search.CachedAt)
                .FirstOrDefault();
            return Task.FromResult<CachedSearch?>(match);
        }
    }

    // Compatibilité avec les clients compilés avant l'ajout de la séparation du cache par mode.
    public Task<CachedSearch?> FindRelevantSearchAsync(Guid conversationId, string query, CancellationToken ct) =>
        FindRelevantSearchAsync(conversationId, query, ChatMode.Web, ct);

    public Task SaveSearchAsync(Guid conversationId, CachedSearch search, CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        var entry = cache.GetOrAdd(conversationId, _ => new CacheEntry());
        lock (entry.Sync) {
            entry.Searches.RemoveAll(item => item.Mode == search.Mode && string.Equals(item.Query, search.Query, StringComparison.OrdinalIgnoreCase));
            entry.Searches.Add(search);
            if (entry.Searches.Count > MaxSearches)
                entry.Searches.RemoveRange(0, entry.Searches.Count - MaxSearches);
            entry.ExpiresAt = DateTimeOffset.UtcNow.Add(Lifetime);
        }
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ConversationTurn>> AppendAsync(Guid conversationId, ConversationTurn turn, CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        CleanupExpired();
        var entry = cache.GetOrAdd(conversationId, _ => new CacheEntry());
        lock (entry.Sync) {
            if (entry.Turns.Count == 0)
                entry.Title = CreateTitle(turn.Question);
            entry.Turns.Add(turn);
            if (entry.Turns.Count > MaxTurns)
                entry.Turns.RemoveRange(0, entry.Turns.Count - MaxTurns);
            entry.ExpiresAt = DateTimeOffset.UtcNow.Add(Lifetime);
            entry.UpdatedAt = DateTimeOffset.UtcNow;
            return Task.FromResult<IReadOnlyList<ConversationTurn>>(entry.Turns.ToArray());
        }
    }

    public Task RemoveAsync(Guid conversationId, CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        cache.TryRemove(conversationId, out _);
        return Task.CompletedTask;
    }

    private void CleanupExpired() {
        var now = DateTimeOffset.UtcNow;
        foreach (var item in cache.Where(item => item.Value.ExpiresAt <= now))
            cache.TryRemove(item.Key, out _);
        if (cache.Count <= MaxConversations) return;
        foreach (var item in cache.OrderBy(item => item.Value.ExpiresAt).Take(cache.Count - MaxConversations))
            cache.TryRemove(item.Key, out _);
    }

    private static string CreateTitle(string question) {
        var title = string.Join(' ', question.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return title.Length <= 60 ? title : title[..57] + "...";
    }

    private static string NormalizeCacheQuery(string value) =>
        string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    private sealed class CacheEntry {
        public object Sync { get; } = new();
        public List<ConversationTurn> Turns { get; } = [];
        public List<CachedSearch> Searches { get; } = [];
        public string Title { get; set; } = "Nouvelle conversation";
        public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
        public DateTimeOffset ExpiresAt { get; set; } = DateTimeOffset.UtcNow.Add(Lifetime);
    }
}

public sealed class SafeWebContentService(HttpClient client) : IWebContentService {
    private static readonly TimeSpan PageLifetime = TimeSpan.FromHours(1);
    private const int MaxPages = 5;
    private const int MaxCachedPages = 200;
    private const int MaxBytes = 2 * 1024 * 1024;
    private const int MaxExtractedCharacters = 100_000;
    private const int ChunkCharacters = 2400;
    private const int ChunkOverlap = 200;
    private const int MaxChunks = 5;
    private readonly ConcurrentDictionary<string, CachedPage> pages = new(StringComparer.OrdinalIgnoreCase);

    public async Task<IReadOnlyList<WebChunk>> GetRelevantChunksAsync(IReadOnlyList<SearchResult> sources, string question, CancellationToken ct) {
        CleanupCache();
        var selected = sources
            .Where(source => Uri.TryCreate(source.Url, UriKind.Absolute, out _))
            .DistinctBy(source => NormalizeUrl(source.Url), StringComparer.OrdinalIgnoreCase)
            .Take(MaxPages)
            .ToArray();
        using var gate = new SemaphoreSlim(3);
        var downloads = selected.Select(async source => {
            await gate.WaitAsync(ct);
            try { return await GetPageAsync(source, ct); }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TaskCanceledException or SocketException) { return null; }
            finally { gate.Release(); }
        });
        var loadedPages = (await Task.WhenAll(downloads)).Where(page => page is not null).Cast<LoadedPage>().ToArray();
        var questionTokens = Tokens(question);
        return loadedPages
            .SelectMany(page => SplitIntoChunks(page.Text).Select(text => new WebChunk(page.SourceId, page.Url, text, Relevance(questionTokens, Tokens(text)))))
            .GroupBy(chunk => chunk.SourceId)
            .Select(group => group.OrderByDescending(chunk => chunk.Relevance).First())
            .OrderByDescending(chunk => chunk.Relevance)
            .ThenBy(chunk => chunk.SourceId)
            .Take(MaxChunks)
            .ToArray();
    }

    private async Task<LoadedPage?> GetPageAsync(SearchResult source, CancellationToken ct) {
        var key = NormalizeUrl(source.Url);
        if (pages.TryGetValue(key, out var cached) && cached.ExpiresAt > DateTimeOffset.UtcNow)
            return new(source.Id, source.Url, cached.Text);
        var text = await DownloadTextAsync(new Uri(source.Url), ct);
        if (string.IsNullOrWhiteSpace(text)) return null;
        pages[key] = new(text, DateTimeOffset.UtcNow.Add(PageLifetime));
        return new(source.Id, source.Url, text);
    }

    private async Task<string> DownloadTextAsync(Uri initialUri, CancellationToken ct) {
        var uri = initialUri;
        for (var redirect = 0; redirect <= 3; redirect++) {
            await ValidatePublicUriAsync(uri, ct);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location) {
                uri = location.IsAbsoluteUri ? location : new Uri(uri, location);
                continue;
            }
            response.EnsureSuccessStatusCode();
            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (mediaType is null || (!mediaType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) && !mediaType.StartsWith("text/plain", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Type de contenu Web non pris en charge.");
            if (response.Content.Headers.ContentLength is > MaxBytes)
                throw new InvalidOperationException("Page Web trop volumineuse.");
            var bytes = await ReadLimitedAsync(await response.Content.ReadAsStreamAsync(ct), ct);
            var encoding = GetEncoding(response.Content.Headers.ContentType?.CharSet);
            var rawText = encoding.GetString(bytes);
            if (mediaType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) &&
                TryGetInterstitialDestination(rawText, uri, out var destination)) {
                uri = destination;
                continue;
            }
            return ExtractText(rawText);
        }
        throw new HttpRequestException("Trop de redirections Web.");
    }

    private static async Task<byte[]> ReadLimitedAsync(Stream stream, CancellationToken ct) {
        using var output = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (true) {
            var read = await stream.ReadAsync(buffer, ct);
            if (read == 0) break;
            if (output.Length + read > MaxBytes) throw new InvalidOperationException("Page Web trop volumineuse.");
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
        }
        return output.ToArray();
    }

    private static bool TryGetInterstitialDestination(string html, Uri currentUri, out Uri destination) {
        destination = null!;
        var isInterstitial = html.Contains("Check this link before continuing", StringComparison.OrdinalIgnoreCase) ||
            html.Contains("Continue to this site", StringComparison.OrdinalIgnoreCase) ||
            html.Contains("Vérifiez ce lien avant de continuer", StringComparison.OrdinalIgnoreCase) ||
            html.Contains("Continuer vers ce site", StringComparison.OrdinalIgnoreCase);
        if (!isInterstitial) return false;

        var links = Regex.Matches(html, @"<a\b[^>]*href\s*=\s*[""'](?<url>https?://[^""']+)[""'][^>]*>(?<text>[\s\S]*?)</a>", RegexOptions.IgnoreCase);
        foreach (Match link in links) {
            var label = WebUtility.HtmlDecode(Regex.Replace(link.Groups["text"].Value, "<[^>]+>", " "));
            if (!label.Contains("Continue to this site", StringComparison.OrdinalIgnoreCase) &&
                !label.Contains("Continuer vers ce site", StringComparison.OrdinalIgnoreCase))
                continue;
            var url = WebUtility.HtmlDecode(link.Groups["url"].Value);
            if (Uri.TryCreate(url, UriKind.Absolute, out var candidate) && !candidate.Host.Equals(currentUri.Host, StringComparison.OrdinalIgnoreCase)) {
                destination = candidate;
                return true;
            }
        }
        return false;
    }

    private static async Task ValidatePublicUriAsync(Uri uri, CancellationToken ct) {
        if (uri.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(uri.Host) || uri.IsDefaultPort is false && uri.Port is <= 0)
            throw new InvalidOperationException("URL Web invalide.");
        var addresses = await Dns.GetHostAddressesAsync(uri.DnsSafeHost, ct);
        if (addresses.Length == 0 || addresses.Any(IsPrivateAddress))
            throw new InvalidOperationException("Destination réseau privée interdite.");
    }

    private static bool IsPrivateAddress(IPAddress address) {
        if (IPAddress.IsLoopback(address)) return true;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetwork) {
            var b = address.GetAddressBytes();
            return b[0] is 0 or 10 or 127 || b[0] >= 224 || b[0] == 169 && b[1] == 254 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168;
        }
        return address.IsIPv6LinkLocal || address.IsIPv6Multicast || address.IsIPv6SiteLocal || address.Equals(IPAddress.IPv6None);
    }

    private static string ExtractText(string value) {
        var text = Regex.Replace(value, @"<(script|style|noscript|svg|head)\b[^>]*>[\s\S]*?</\1>", " ", RegexOptions.IgnoreCase);
        var primary = Regex.Match(text, @"<article\b[^>]*>([\s\S]*)</article>", RegexOptions.IgnoreCase);
        if (!primary.Success)
            primary = Regex.Match(text, @"<main\b[^>]*>([\s\S]*)</main>", RegexOptions.IgnoreCase);
        if (primary.Success)
            text = primary.Groups[1].Value;
        text = Regex.Replace(text, @"<(nav|header|footer|aside|form|dialog)\b[^>]*>[\s\S]*?</\1>", " ", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<!--([\s\S]*?)-->", " ");
        text = Regex.Replace(text, @"</?(?:p|div|article|section|main|h[1-6]|li|br|tr|blockquote)\b[^>]*>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<[^>]+>", " ");
        text = WebUtility.HtmlDecode(text);
        text = Regex.Replace(text, @"[\t\f\v ]+", " ");
        text = Regex.Replace(text, @"\s*\r?\n\s*", "\n");
        text = Regex.Replace(text, @"\n{3,}", "\n\n").Trim();
        return text[..Math.Min(text.Length, MaxExtractedCharacters)];
    }

    private static IEnumerable<string> SplitIntoChunks(string text) {
        if (text.Length <= ChunkCharacters) { yield return text; yield break; }
        for (var start = 0; start < text.Length;) {
            var length = Math.Min(ChunkCharacters, text.Length - start);
            var end = start + length;
            if (end < text.Length) {
                var boundary = text.LastIndexOfAny(['\n', '.', '!', '?'], end - 1, length);
                if (boundary > start + ChunkCharacters / 2) end = boundary + 1;
            }
            yield return text[start..end].Trim();
            if (end >= text.Length) break;
            start = Math.Max(start + 1, end - ChunkOverlap);
        }
    }

    private static HashSet<string> Tokens(string value) => Regex.Matches(value, @"[\p{L}\p{N}.+#-]+")
        .Select(match => match.Value.ToLowerInvariant())
        .Where(token => token.Length > 2)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static double Relevance(HashSet<string> question, HashSet<string> chunk) =>
        question.Count == 0 ? 0 : (double)question.Intersect(chunk, StringComparer.OrdinalIgnoreCase).Count() / question.Count;

    private static string NormalizeUrl(string value) => new UriBuilder(value) { Fragment = "" }.Uri.AbsoluteUri.TrimEnd('/');

    private static Encoding GetEncoding(string? charset) {
        if (string.IsNullOrWhiteSpace(charset)) return Encoding.UTF8;
        try { return Encoding.GetEncoding(charset.Trim('"', '\'')); }
        catch (ArgumentException) { return Encoding.UTF8; }
    }

    private void CleanupCache() {
        var now = DateTimeOffset.UtcNow;
        foreach (var page in pages.Where(page => page.Value.ExpiresAt <= now)) pages.TryRemove(page.Key, out _);
        if (pages.Count <= MaxCachedPages) return;
        foreach (var page in pages.OrderBy(page => page.Value.ExpiresAt).Take(pages.Count - MaxCachedPages)) pages.TryRemove(page.Key, out _);
    }

    private sealed record CachedPage(string Text, DateTimeOffset ExpiresAt);
    private sealed record LoadedPage(int SourceId, string Url, string Text);
}

#if PLAYWRIGHT
public sealed class PlaywrightSearchProvider : IPlaywrightSearchProvider, IHostedService, IAsyncDisposable {
    private readonly SemaphoreSlim gate = new(1, 1);
    private IPlaywright? playwright;
    private IBrowser? browser;
    private IBrowserContext? context;
    private IPage? page;
    private Exception? startupError;
    private bool disposed;
    private DateTimeOffset braveBlockedUntil;

    public async Task StartAsync(CancellationToken cancellationToken) {
        try {
            playwright = await Microsoft.Playwright.Playwright.CreateAsync();
            browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions {
                Channel = "msedge",
                Headless = true
            });
            context = await browser.NewContextAsync(new BrowserNewContextOptions {
                Locale = "fr-FR",
                ViewportSize = new ViewportSize { Width = 1365, Height = 768 }
            });
            page = await context.NewPageAsync();
        }
        catch (Exception ex) {
            startupError = ex;
        }
    }

    public async Task<SearchResponse> SearchAsync(SearchRequest request, CancellationToken ct) {
        var timer = Stopwatch.StartNew();
        await gate.WaitAsync(ct);
        try {
            if (startupError is not null)
                throw new InvalidOperationException("Playwright n'a pas pu démarrer Microsoft Edge.", startupError);
            if (page is null)
                throw new InvalidOperationException("Playwright n'est pas initialisé.");

            var warnings = new List<string>();
            var requestedEngine = request.Engines?.FirstOrDefault();
            List<SearchResult> results;
            if (string.Equals(requestedEngine, "bing", StringComparison.OrdinalIgnoreCase)) {
                results = await SearchBingAsync(page, request.Query, warnings, ct);
            } else if (string.Equals(requestedEngine, "brave", StringComparison.OrdinalIgnoreCase)) {
                results = await SearchBraveAsync(page, request.Query, warnings, ct);
            } else {
                results = await SearchBraveAsync(page, request.Query, warnings, ct);
                if (results.Count == 0)
                    results = await SearchBingAsync(page, request.Query, warnings, ct);
            }

            var normalized = SearchNormalizer.Normalize(results, request.Limit);
            return new(normalized, "", timer.Elapsed.TotalMilliseconds, warnings.Distinct().ToArray());
        }
        finally {
            gate.Release();
        }
    }

    private async Task<List<SearchResult>> SearchBraveAsync(IPage page, string query, List<string> warnings, CancellationToken ct) {
        if (braveBlockedUntil > DateTimeOffset.UtcNow) {
            warnings.Add($"Brave est temporairement suspendu jusqu'à {braveBlockedUntil:HH:mm} après une demande de vérification humaine.");
            return [];
        }
        ct.ThrowIfCancellationRequested();
        await page.GotoAsync("https://search.brave.com/", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 30_000 });
        await PauseNaturallyAsync(ct);
        var searchBox = page.Locator("textarea[name='q'], input[name='q'], textarea[type='search'], input[type='search']").First;
        await searchBox.ClickAsync();
        await searchBox.FillAsync("");
        await searchBox.PressSequentiallyAsync(query, new LocatorPressSequentiallyOptions { Delay = Random.Shared.Next(45, 95) });
        await PauseNaturallyAsync(ct);
        await searchBox.PressAsync("Enter");
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded, new PageWaitForLoadStateOptions { Timeout = 30_000 });
        await PauseNaturallyAsync(ct);
        ct.ThrowIfCancellationRequested();
        var body = await page.Locator("body").InnerTextAsync(new LocatorInnerTextOptions { Timeout = 10_000 });
        if (page.Url.Contains("captcha", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("trafic inhabituel", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("trafic exceptionnel", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("vérifier que c'est bien vous", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("vérification que vous n'êtes pas un robot", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("faites glisser le curseur", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("une petite vérification avant de poursuivre", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("verify you are human", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("captcha", StringComparison.OrdinalIgnoreCase)) {
            braveBlockedUntil = DateTimeOffset.UtcNow.AddMinutes(15);
            warnings.Add("Brave demande une vérification humaine ; aucun contournement n'a été tenté.");
            return [];
        }

        var links = page.Locator("#results a[href]:has(h2), main a[href]:has(h2), a.result-header[href]");
        var count = Math.Min(await links.CountAsync(), 10);
        var results = new List<SearchResult>(count);
        for (var index = 0; index < count; index++) {
            var link = links.Nth(index);
            var href = await link.GetAttributeAsync("href");
            var heading = link.Locator("h2");
            var title = await heading.CountAsync() > 0 ? await heading.First.InnerTextAsync() : await link.InnerTextAsync();
            if (Uri.TryCreate(href, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
                results.Add(new(0, title.Trim(), uri.AbsoluteUri, "", "playwright-brave", count - index));
        }
        if (results.Count == 0) warnings.Add("Brave n'a retourné aucun résultat exploitable via Playwright.");
        return results;
    }

    private static async Task<List<SearchResult>> SearchBingAsync(IPage page, string query, List<string> warnings, CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        var escapedQuery = Uri.EscapeDataString(query);
        var searchUrl = $"https://www.bing.com/search?q={escapedQuery}&form=QBLH&sp=-1&lq=0&pq={escapedQuery}&qs=n&sk=&setlang=fr";
        await page.GotoAsync(searchUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 30_000 });
        try {
            await page.Locator("li.b_algo h2 a").First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 15_000 });
        }
        catch (PlaywrightException) {
            warnings.Add("Bing n'a pas affiché ses résultats dans le délai attendu.");
        }
        await PauseNaturallyAsync(ct);
        ct.ThrowIfCancellationRequested();
        var links = page.Locator("li.b_algo h2 a");
        var count = Math.Min(await links.CountAsync(), 5);
        var results = new List<SearchResult>(count);
        for (var index = 0; index < count; index++) {
            var link = links.Nth(index);
            var href = await link.GetAttributeAsync("href");
            var title = await link.InnerTextAsync();
            var item = link.Locator("xpath=ancestor::li[contains(concat(' ', normalize-space(@class), ' '), ' b_algo ')][1]");
            var snippet = item.Locator(".b_caption p, .b_snippet, p").First;
            var content = await snippet.CountAsync() > 0 ? (await snippet.InnerTextAsync()).Trim() : "";
            if (content.Length > 1500) content = content[..1500];
            if (Uri.TryCreate(href, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
                results.Add(new(0, title.Trim(), uri.AbsoluteUri, content, "playwright-bing", count - index));
        }
        if (results.Count == 0) warnings.Add("Bing n'a retourné aucun résultat exploitable via Playwright.");
        return results;
    }

    private static Task PauseNaturallyAsync(CancellationToken ct) =>
        Task.Delay(Random.Shared.Next(350, 900), ct);

    public async Task StopAsync(CancellationToken cancellationToken) => await DisposeAsync();

    public async ValueTask DisposeAsync() {
        if (disposed) return;
        disposed = true;
        if (page is not null) await page.CloseAsync();
        if (context is not null) await context.CloseAsync();
        if (browser is not null) await browser.CloseAsync();
        playwright?.Dispose();
        gate.Dispose();
    }
}
#endif

public sealed class SearXngSearchProvider(HttpClient client) : ISearchProvider {
    public async Task<SearchResponse> SearchAsync(SearchRequest request, CancellationToken ct) {
        if (request.Engines is { Length: > 0 })
            return await TrySearchOnceAsync(request, ct);
        var timer = Stopwatch.StartNew();
        var google = await TrySearchOnceAsync(request with { Engines = ["google cse"] }, ct);
        if (google.Results.Count > 0)
            return google with { ElapsedMs = timer.Elapsed.TotalMilliseconds };
        var brave = await TrySearchOnceAsync(request with { Engines = ["brave"] }, ct);
        
        if (brave.Results.Count > 0)
            return brave with {
                ElapsedMs = timer.Elapsed.TotalMilliseconds,
                Warnings = google.Warnings.Concat(brave.Warnings).Distinct().ToArray()
            };

        return new SearchResponse(
            [],
            "",
            timer.Elapsed.TotalMilliseconds,
            google.Warnings.Concat(brave.Warnings).Distinct().ToArray());
    }

    private async Task<SearchResponse> TrySearchOnceAsync(SearchRequest request, CancellationToken ct) {
        var timer = Stopwatch.StartNew();
        try {
            return await SearchOnceAsync(request, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) {
            var engine = request.Engines is { Length: > 0 } ? string.Join(", ", request.Engines) : "SearXNG";
            return new SearchResponse([], "", timer.Elapsed.TotalMilliseconds, [$"{engine} indisponible : {ex.Message}"]);
        }
    }

    private async Task<SearchResponse> SearchOnceAsync(SearchRequest request, CancellationToken ct) {
        var timer = Stopwatch.StartNew();
        var path = $"search?format=json&q={Uri.EscapeDataString(request.Query)}&language={Uri.EscapeDataString(request.Language)}&safesearch={Math.Clamp(request.SafeSearch, 0, 2)}";
        if (request.TimeRange is "day" or "month" or "year") path += "&time_range=" + request.TimeRange;
        if (request.Engines is { Length: > 0 }) path += "&engines=" + Uri.EscapeDataString(string.Join(",", request.Engines));
        using var response = await client.GetAsync(path, ct);
        var raw = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode) {
            var detail = raw.Length == 0 ? response.ReasonPhrase ?? "erreur inconnue" : Regex.Replace(raw, @"\s+", " ").Trim();
            if (detail.Length > 300) detail = detail[..300] + "...";
            throw new HttpRequestException($"SearXNG HTTP {(int)response.StatusCode} : {detail}", null, response.StatusCode);
        }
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
