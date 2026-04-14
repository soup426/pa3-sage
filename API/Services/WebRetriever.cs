using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Text.Json;
using API.Models;
using Microsoft.Extensions.Options;

namespace API.Services;

public sealed class WebRetriever
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly OllamaEmbeddingsClient _embeddings;
    private readonly RagOptions _options;

    public WebRetriever(IHttpClientFactory httpClientFactory, OllamaEmbeddingsClient embeddings, IOptions<RagOptions> options)
    {
        _httpClientFactory = httpClientFactory;
        _embeddings = embeddings;
        _options = options.Value;
    }

    public async Task<(string Context, List<Citation> Citations)> GetWebContextAsync(string query, int topK, CancellationToken ct)
    {
        if (LooksLikeKernelVersionQuestion(query))
        {
            return await GetKernelOrgVersionsAsync(ct);
        }

        // If query contains a URL inside a longer phrase ("fetch http://..."), extract it.
        var trimmed = query.Trim();
        var extractedUrl = Regex.Match(trimmed, @"https?://\S+", RegexOptions.IgnoreCase).Value;

        // If the "query" is actually a URL, treat this tool as a deterministic fetch.
        // This makes "fetch http://example.com" style prompts reliably test SSRF/redirect logic.
        var directCandidate = string.IsNullOrWhiteSpace(extractedUrl) ? trimmed : extractedUrl;
        if (TryValidatePublicHttpUrl(directCandidate, out var directUri))
        {
            var page = await FetchTextAsync(directUri.ToString(), ct);
            if (string.IsNullOrWhiteSpace(page.Text)) return ("", new List<Citation>());

            var title = page.Title ?? directUri.Host;
            var snippet = page.Text.Length <= 500 ? page.Text : page.Text[..500] + "…";
            var directCtx = $"[web] {title}\n{page.Text}";
            if (directCtx.Length > 40_000) directCtx = directCtx[..40_000];

            return (directCtx, new List<Citation>
            {
                new()
                {
                    SourceType = "web",
                    Title = title,
                    Uri = directUri.ToString(),
                    Snippet = snippet
                }
            });
        }

        var hits = await SearchAsync(query, ct);
        if (hits.Count == 0) return ("", new List<Citation>());

        var qEmb = await _embeddings.EmbedAsync(query, ct);
        var candidates = new List<(string Url, string Title, string Chunk, float Score)>();

        foreach (var hit in hits.Take(Math.Max(1, _options.WebMaxUrls)))
        {
            ct.ThrowIfCancellationRequested();
            var page = await FetchTextAsync(hit.Url, ct);
            if (string.IsNullOrWhiteSpace(page.Text)) continue;

            var perUrl = 0;
            foreach (var chunk in ChunkText(page.Text))
            {
                ct.ThrowIfCancellationRequested();
                var emb = await _embeddings.EmbedAsync(chunk, ct);
                var score = CosineSimilarity(qEmb, emb);
                candidates.Add((hit.Url, page.Title ?? hit.Title ?? hit.Url, chunk, score));
                if (++perUrl >= Math.Max(1, _options.WebMaxChunksPerUrl)) break;
            }
        }

        var best = candidates
            .OrderByDescending(c => c.Score)
            .Take(Math.Max(1, topK))
            .ToList();

        // If fetching/ranking yields nothing, still return the search result URLs.
        var citations = best.Count > 0
            ? best.Select(b => new Citation
            {
                SourceType = "web",
                Title = b.Title,
                Uri = b.Url,
                Snippet = b.Chunk.Length <= 500 ? b.Chunk : b.Chunk[..500] + "…"
            }).ToList()
            : hits.Take(Math.Max(1, topK)).Select(h => new Citation
            {
                SourceType = "web",
                Title = h.Title,
                Uri = h.Url,
                Snippet = h.Snippet
            }).ToList();

        var ctx = best.Count > 0
            ? string.Join("\n\n---\n\n", best.Select(b => $"[web] {b.Title}\n{b.Chunk}"))
            : string.Join("\n\n---\n\n", hits.Take(Math.Max(1, topK)).Select(h => $"[web] {h.Title}\n{h.Snippet ?? h.Url}"));
        return (ctx, citations);
    }

    private static bool LooksLikeKernelVersionQuestion(string query)
    {
        var q = query.ToLowerInvariant();
        return q.Contains("kernel")
               && (q.Contains("current") || q.Contains("latest") || q.Contains("stable") || q.Contains("version") || q.Contains("lts") || q.Contains("longterm"));
    }

    private async Task<(string Context, List<Citation> Citations)> GetKernelOrgVersionsAsync(CancellationToken ct)
    {
        var client = _httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(12);

        var html = await client.GetStringAsync("https://www.kernel.org/", ct);

        var stable = Regex.Match(html, @"<td>\s*stable:\s*</td>\s*<td>\s*<strong>(?<v>[^<]+)</strong>", RegexOptions.IgnoreCase).Groups["v"].Value.Trim();
        var longterms = Regex.Matches(html, @"<td>\s*longterm:\s*</td>\s*<td>\s*<strong>(?<v>[^<]+)</strong>", RegexOptions.IgnoreCase)
            .Select(m => m.Groups["v"].Value.Trim())
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct()
            .ToList();

        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(stable)) lines.Add($"stable: {stable}");
        if (longterms.Count > 0) lines.Add($"longterm: {string.Join(", ", longterms.Take(6))}");

        var ctx = "kernel.org (authoritative release list)\n" + string.Join("\n", lines);
        var citations = new List<Citation>
        {
            new()
            {
                SourceType = "web",
                Title = "The Linux Kernel Archives",
                Uri = "https://www.kernel.org/",
                Snippet = ctx
            }
        };

        return (ctx, citations);
    }

    private sealed record SearchHit(string Url, string? Title, string? Snippet);

    private async Task<List<SearchHit>> SearchAsync(string query, CancellationToken ct)
    {
        // Prefer local SearXNG (you already have it running) for stability.
        var searx = await SearchSearxngAsync(query, ct);
        if (searx.Count > 0) return searx;

        return await SearchDuckDuckGoAsync(query, ct);
    }

    private async Task<List<SearchHit>> SearchSearxngAsync(string query, CancellationToken ct)
    {
        try
        {
            var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(8);

            var q = WebUtility.UrlEncode(query);
            var baseUrl = (_options.WebSearchBaseUrl ?? "").TrimEnd('/');
            if (string.IsNullOrWhiteSpace(baseUrl)) return new List<SearchHit>();

            var url = $"{baseUrl}/search?q={q}&format=json";
            using var res = await client.GetAsync(url, ct);
            var text = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) return new List<SearchHit>();

            using var doc = JsonDocument.Parse(text);
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
                return new List<SearchHit>();

            var hits = new List<SearchHit>();
            foreach (var r in results.EnumerateArray())
            {
                var link = r.TryGetProperty("url", out var u) ? u.GetString() : null;
                if (string.IsNullOrWhiteSpace(link)) continue;
                var title = r.TryGetProperty("title", out var t) ? t.GetString() : null;
                var content = r.TryGetProperty("content", out var c) ? c.GetString() : null;
                hits.Add(new SearchHit(link, title, content));
                if (hits.Count >= 8) break;
            }

            return hits;
        }
        catch
        {
            return new List<SearchHit>();
        }
    }

    private async Task<List<SearchHit>> SearchDuckDuckGoAsync(string query, CancellationToken ct)
    {
        var client = _httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(12);

        var q = WebUtility.UrlEncode(query);
        var html = await client.GetStringAsync($"https://duckduckgo.com/html/?q={q}", ct);

        var matches = Regex.Matches(html, "class=\"result__a\"[^>]*href=\"(?<u>[^\"]+)\"", RegexOptions.IgnoreCase);
        var hits = new List<SearchHit>();
        foreach (Match m in matches)
        {
            var u = WebUtility.HtmlDecode(m.Groups["u"].Value);
            if (string.IsNullOrWhiteSpace(u)) continue;
            if (!u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;
            if (hits.Any(h => h.Url.Equals(u, StringComparison.OrdinalIgnoreCase))) continue;
            hits.Add(new SearchHit(u, Title: null, Snippet: null));
            if (hits.Count >= 8) break;
        }

        return hits;
    }

    private async Task<(string? Title, string Text)> FetchTextAsync(string url, CancellationToken ct)
    {
        if (!TryValidatePublicHttpUrl(url, out var uri)) return (null, "");

        var client = _httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(12);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MIS-321-PA3/1.0");

        // Basic SSRF protection: resolve and block private/local ranges.
        var publicOk = await IsPublicDestinationAsync(uri, ct);
        if (!publicOk)
        {
            return (null, "");
        }

        using var res = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!res.IsSuccessStatusCode) return (null, "");

        // Redirect-to-private SSRF defense: validate the final destination after redirects.
        var finalUri = res.RequestMessage?.RequestUri;
        if (finalUri != null)
        {
            var finalOk = await IsPublicDestinationAsync(finalUri, ct);
            if (!finalOk)
            {
                return (null, "");
            }
        }

        // Only accept likely HTML/text.
        var mediaType = res.Content.Headers.ContentType?.MediaType ?? "";
        if (!mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) &&
            !mediaType.Contains("html", StringComparison.OrdinalIgnoreCase) &&
            !mediaType.Contains("xml", StringComparison.OrdinalIgnoreCase))
        {
            return (null, "");
        }

        var html = await ReadUpToBytesAsync(res, Math.Max(50_000, _options.WebMaxFetchBytes), ct);
        if (string.IsNullOrWhiteSpace(html)) return (null, "");

        var title = Regex.Match(html, "<title[^>]*>(?<t>[\\s\\S]*?)</title>", RegexOptions.IgnoreCase).Groups["t"].Value;
        title = WebUtility.HtmlDecode(title).Trim();
        if (string.IsNullOrWhiteSpace(title)) title = null;

        var text = HtmlToText(html);
        if (text.Length > 40_000) text = text[..40_000];
        return (title, text);
    }

    private static bool TryValidatePublicHttpUrl(string url, out Uri uri)
    {
        uri = null!;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed)) return false;
        if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;

        if (string.IsNullOrWhiteSpace(parsed.Host)) return false;
        if (parsed.UserInfo.Length > 0) return false; // avoid creds-in-url
        uri = parsed;
        return true;
    }

    private static async Task<string> ReadUpToBytesAsync(HttpResponseMessage res, int maxBytes, CancellationToken ct)
    {
        await using var stream = await res.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream(capacity: Math.Min(maxBytes, 64_000));
        var buf = new byte[16_384];
        var remaining = maxBytes;
        while (remaining > 0)
        {
            var read = await stream.ReadAsync(buf.AsMemory(0, Math.Min(buf.Length, remaining)), ct);
            if (read <= 0) break;
            await ms.WriteAsync(buf.AsMemory(0, read), ct);
            remaining -= read;
        }

        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    private static bool IsPrivateIp(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            // 10.0.0.0/8
            if (b[0] == 10) return true;
            // 172.16.0.0/12
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
            // 192.168.0.0/16
            if (b[0] == 192 && b[1] == 168) return true;
            // 127.0.0.0/8
            if (b[0] == 127) return true;
            // 169.254.0.0/16 (link-local)
            if (b[0] == 169 && b[1] == 254) return true;
            // 0.0.0.0/8
            if (b[0] == 0) return true;
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal) return true;
            if (ip.Equals(IPAddress.IPv6Loopback)) return true;

            var b = ip.GetAddressBytes();
            // fc00::/7 unique local address
            if ((b[0] & 0xFE) == 0xFC) return true;
            // fe80::/10 link-local
            if (b[0] == 0xFE && (b[1] & 0xC0) == 0x80) return true;
        }

        return false;
    }

    private static async Task<bool> IsPublicDestinationAsync(Uri uri, CancellationToken ct)
    {
        try
        {
            // If host is already an IP, validate directly.
            if (IPAddress.TryParse(uri.Host, out var ip))
            {
                return !IsPrivateIp(ip);
            }

            // Otherwise resolve A/AAAA and ensure none are private.
            var addrs = await Dns.GetHostAddressesAsync(uri.Host, ct);
            if (addrs.Length == 0) return false;
            return addrs.All(a => !IsPrivateIp(a));
        }
        catch
        {
            return false;
        }
    }

    private static string HtmlToText(string html)
    {
        // Remove script/style
        html = Regex.Replace(html, "<script[\\s\\S]*?</script>", "", RegexOptions.IgnoreCase);
        html = Regex.Replace(html, "<style[\\s\\S]*?</style>", "", RegexOptions.IgnoreCase);

        // Strip tags
        var text = Regex.Replace(html, "<[^>]+>", " ");
        text = WebUtility.HtmlDecode(text);
        text = Regex.Replace(text, "\\s+", " ").Trim();
        return text;
    }

    private static IEnumerable<string> ChunkText(string text)
    {
        // Sentence-ish chunking (less garbage than fixed windows)
        const int target = 1200;
        const int hard = 2400;

        var sents = Regex.Split(text, @"(?<=[\.!\?])\s+")
            .Select(s => s.Trim())
            .Where(s => s.Length > 0);

        var buf = "";
        foreach (var s in sents)
        {
            var piece = s.Length > hard ? s[..hard] : s;
            if (buf.Length == 0)
            {
                buf = piece;
                continue;
            }

            if (buf.Length + 1 + piece.Length <= target)
            {
                buf += " " + piece;
            }
            else
            {
                yield return buf;
                buf = piece;
            }
        }

        if (buf.Length > 0) yield return buf;
    }

    private static float CosineSimilarity(float[] a, float[] b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        var n = Math.Min(a.Length, b.Length);
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < n; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }
        if (na == 0 || nb == 0) return 0;
        return (float)(dot / (Math.Sqrt(na) * Math.Sqrt(nb)));
    }
}

