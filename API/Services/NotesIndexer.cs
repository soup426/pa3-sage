using Microsoft.Extensions.Options;
using System.Text.RegularExpressions;

namespace API.Services;

public sealed class NotesIndexer
{
    private readonly RagOptions _options;
    private readonly RagRepository _repo;
    private readonly OllamaEmbeddingsClient _embeddings;

    public NotesIndexer(IOptions<RagOptions> options, RagRepository repo, OllamaEmbeddingsClient embeddings)
    {
        _options = options.Value;
        _repo = repo;
        _embeddings = embeddings;
    }

    public async Task<int> IndexAllAsync(CancellationToken ct)
    {
        var root = _options.ObsidianNotesPath;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            throw new InvalidOperationException($"Obsidian notes path not found: '{root}'");
        }

        var files = Directory.EnumerateFiles(root, "*.md", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}.obsidian{Path.DirectorySeparatorChar}"))
            .ToList();

        var indexedDocs = 0;

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();

            var text = await File.ReadAllTextAsync(file, ct);
            if (string.IsNullOrWhiteSpace(text)) continue;

            var cleaned = CleanObsidianMarkdown(text);
            if (string.IsNullOrWhiteSpace(cleaned)) continue;

            var hash = RagRepository.Sha256Hex(cleaned);
            var existing = await _repo.FindDocumentIdByHashAsync("notes", hash, ct);
            if (existing != null) continue;

            var title = Path.GetFileNameWithoutExtension(file);
            await using var conn = await _repo.OpenConnectionAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(ct);
            try
            {
                var docId = await _repo.InsertDocumentAsync(conn, (MySqlConnector.MySqlTransaction)tx, "notes", title, uri: null, path: file, contentHash: hash, ct);

                var chunks = ChunkMarkdown(cleaned);
                var chunkIndex = 0;
                foreach (var chunk in chunks)
                {
                    ct.ThrowIfCancellationRequested();
                    var embedding = await _embeddings.EmbedAsync(chunk, ct);
                    await _repo.InsertChunkAsync(conn, (MySqlConnector.MySqlTransaction)tx, docId, chunkIndex++, chunk, embedding, ct);
                }

                await tx.CommitAsync(ct);
            }
            catch
            {
                await tx.RollbackAsync(ct);
                throw;
            }

            indexedDocs++;
        }

        return indexedDocs;
    }

    private static IEnumerable<string> ChunkMarkdown(string text)
    {
        // Simple chunker: split by blank lines, then pack to ~1200 chars.
        var parts = text
            .Split(new[] { "\r\n\r\n", "\n\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Trim())
            .Where(p => p.Length > 0)
            .ToList();

        const int target = 1200;
        const int hardMax = 3000; // keep well under embedding context limits
        var buf = "";

        foreach (var p in parts)
        {
            foreach (var piece in SplitHard(p, hardMax))
            {
                if (buf.Length == 0)
                {
                    buf = piece;
                    continue;
                }

                if (buf.Length + 2 + piece.Length <= target)
                {
                    buf += "\n\n" + piece;
                }
                else
                {
                    yield return buf;
                    buf = piece;
                }
            }
        }

        if (buf.Length > 0) yield return buf;
    }

    private static IEnumerable<string> SplitHard(string text, int maxChars)
    {
        if (text.Length <= maxChars)
        {
            yield return text;
            yield break;
        }

        var i = 0;
        while (i < text.Length)
        {
            var len = Math.Min(maxChars, text.Length - i);
            yield return text.Substring(i, len);
            i += len;
        }
    }

    private static string CleanObsidianMarkdown(string raw)
    {
        var text = raw.Replace("\r\n", "\n");

        // 1) Strip YAML frontmatter (--- ... --- at top)
        if (text.StartsWith("---\n"))
        {
            var end = text.IndexOf("\n---\n", 4, StringComparison.Ordinal);
            if (end >= 0)
            {
                text = text[(end + "\n---\n".Length)..];
            }
        }

        // 2) Remove fenced code blocks entirely (```...```)
        text = Regex.Replace(text, @"```[\s\S]*?```", "", RegexOptions.Multiline);

        // 3) Drop common template sections that are mostly boilerplate
        // (Keeps the main formatted notes, removes the “buttons / study UI / placeholders” style tail.)
        text = CutAtFirstHeader(text, "Before You Move On");
        text = CutAtFirstHeader(text, "Before You");
        text = CutAtFirstHeader(text, "Summary");

        // 4) Cleanup whitespace
        text = Regex.Replace(text, @"[ \t]+\n", "\n");
        text = Regex.Replace(text, @"\n{3,}", "\n\n").Trim();

        return text;
    }

    private static string CutAtFirstHeader(string text, string headerContains)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var l = lines[i].Trim();
            if (l.StartsWith("#") && l.Contains(headerContains, StringComparison.OrdinalIgnoreCase))
            {
                return string.Join("\n", lines.Take(i)).Trim();
            }
        }
        return text;
    }
}

