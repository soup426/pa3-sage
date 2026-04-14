using API.Models;
using Microsoft.Extensions.Options;

namespace API.Services;

public sealed class RagService
{
    private readonly RagOptions _options;
    private readonly NotesIndexer _indexer;
    private readonly RagRepository _repo;
    private readonly OllamaEmbeddingsClient _embeddings;
    private readonly WebRetriever _web;

    private volatile bool _hasAttemptedIndex;
    private readonly SemaphoreSlim _indexLock = new(1, 1);

    public RagService(
        IOptions<RagOptions> options,
        NotesIndexer indexer,
        RagRepository repo,
        OllamaEmbeddingsClient embeddings,
        WebRetriever web)
    {
        _options = options.Value;
        _indexer = indexer;
        _repo = repo;
        _embeddings = embeddings;
        _web = web;
    }

    public async Task<(string Context, List<Citation> Citations)> GetNotesContextAsync(string query, string? courseToken, string? keyword, CancellationToken ct)
    {
        await EnsureIndexedOnceAsync(ct);

        var qEmb = await _embeddings.EmbedAsync(query, ct);
        var maxCandidates = Math.Max(100, _options.NotesMaxCandidates);
        List<RagRepository.RagChunkRow> chunks;
        if (!string.IsNullOrWhiteSpace(courseToken) && !string.IsNullOrWhiteSpace(keyword))
        {
            chunks = await _repo.GetChunksByCourseTokenAndKeywordAsync("notes", courseToken, keyword, maxCandidates, ct);
            // If no matches, fall back to course token only.
            if (chunks.Count == 0)
            {
                chunks = await _repo.GetChunksByCourseTokenAsync("notes", courseToken, maxCandidates, ct);
            }
        }
        else if (!string.IsNullOrWhiteSpace(courseToken))
        {
            chunks = await _repo.GetChunksByCourseTokenAsync("notes", courseToken, maxCandidates, ct);
        }
        else
        {
            chunks = await _repo.GetAllChunksAsync("notes", maxCandidates, ct);
        }

        var scored = chunks
            .Select(c => new
            {
                Chunk = c,
                Score = CosineSimilarity(qEmb, c.Embedding)
            })
            .OrderByDescending(x => x.Score)
            .Take(Math.Max(1, _options.TopK))
            .ToList();

        var citations = new List<Citation>();
        var contextParts = new List<string>();

        foreach (var s in scored)
        {
            citations.Add(new Citation
            {
                SourceType = "notes",
                Title = s.Chunk.Title,
                Path = s.Chunk.Path,
                Snippet = TrimSnippet(s.Chunk.Content)
            });

            contextParts.Add($"[notes] {s.Chunk.Title ?? s.Chunk.Path}\n{s.Chunk.Content}");
        }

        return (string.Join("\n\n---\n\n", contextParts), citations);
    }

    public Task<(string Context, List<Citation> Citations)> GetWebContextAsync(string query, CancellationToken ct)
    {
        return _web.GetWebContextAsync(query, _options.TopK, ct);
    }

    private async Task EnsureIndexedOnceAsync(CancellationToken ct)
    {
        if (_hasAttemptedIndex) return;

        await _indexLock.WaitAsync(ct);
        try
        {
            if (_hasAttemptedIndex) return;
            await _indexer.IndexAllAsync(ct);
            _hasAttemptedIndex = true;
        }
        finally
        {
            _indexLock.Release();
        }
    }

    private static string TrimSnippet(string text)
    {
        text = text.Trim();
        return text.Length <= 500 ? text : text[..500] + "…";
    }

    private static float CosineSimilarity(float[] a, float[] b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        var n = Math.Min(a.Length, b.Length);

        double dot = 0;
        double na = 0;
        double nb = 0;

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

