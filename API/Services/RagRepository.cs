using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MySqlConnector;

namespace API.Services;

public sealed class RagRepository
{
    private readonly IConfiguration _config;

    public RagRepository(IConfiguration config)
    {
        _config = config;
    }

    private MySqlConnection CreateConnection()
    {
        var cs = _config.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(cs))
        {
            throw new InvalidOperationException("Missing ConnectionStrings:Default");
        }

        return new MySqlConnection(cs);
    }

    public async Task<MySqlConnection> OpenConnectionAsync(CancellationToken ct)
    {
        var conn = CreateConnection();
        await conn.OpenAsync(ct);
        return conn;
    }

    public static string Sha256Hex(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        var sb = new StringBuilder(bytes.Length * 2);
        foreach (var b in bytes) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }

    public async Task<long?> FindDocumentIdByHashAsync(string sourceType, string contentHash, CancellationToken ct)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"SELECT id FROM rag_documents WHERE source_type=@source AND content_hash=@hash LIMIT 1;";
        cmd.Parameters.AddWithValue("@source", sourceType);
        cmd.Parameters.AddWithValue("@hash", contentHash);

        var result = await cmd.ExecuteScalarAsync(ct);
        if (result == null || result == DBNull.Value) return null;
        return Convert.ToInt64(result);
    }

    public async Task<long> InsertDocumentAsync(string sourceType, string? title, string? uri, string? path, string contentHash, CancellationToken ct)
    {
        await using var conn = await OpenConnectionAsync(ct);
        return await InsertDocumentAsync(conn, tx: null, sourceType, title, uri, path, contentHash, ct);
    }

    public async Task InsertChunkAsync(long documentId, int chunkIndex, string content, float[] embedding, CancellationToken ct)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await InsertChunkAsync(conn, tx: null, documentId, chunkIndex, content, embedding, ct);
    }

    public async Task<long> InsertDocumentAsync(
        MySqlConnection conn,
        MySqlTransaction? tx,
        string sourceType,
        string? title,
        string? uri,
        string? path,
        string contentHash,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = @"
INSERT INTO rag_documents (source_type, title, uri, path, content_hash)
VALUES (@source, @title, @uri, @path, @hash);";
        cmd.Parameters.AddWithValue("@source", sourceType);
        cmd.Parameters.AddWithValue("@title", (object?)title ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@uri", (object?)uri ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@path", (object?)path ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@hash", contentHash);

        await cmd.ExecuteNonQueryAsync(ct);
        return (long)cmd.LastInsertedId;
    }

    public async Task InsertChunkAsync(
        MySqlConnection conn,
        MySqlTransaction? tx,
        long documentId,
        int chunkIndex,
        string content,
        float[] embedding,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = @"
INSERT INTO rag_chunks (document_id, chunk_index, content, embedding_json)
VALUES (@docId, @idx, @content, @emb);";
        cmd.Parameters.AddWithValue("@docId", documentId);
        cmd.Parameters.AddWithValue("@idx", chunkIndex);
        cmd.Parameters.AddWithValue("@content", content);
        cmd.Parameters.AddWithValue("@emb", JsonSerializer.Serialize(embedding));

        await cmd.ExecuteNonQueryAsync(ct);
    }

    public sealed record RagChunkRow(
        long ChunkId,
        string SourceType,
        string? Title,
        string? Uri,
        string? Path,
        string Content,
        float[] Embedding
    );

    public async Task<List<RagChunkRow>> GetAllChunksAsync(string sourceType, CancellationToken ct)
    {
        var rows = new List<RagChunkRow>();
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
SELECT c.id, d.source_type, d.title, d.uri, d.path, c.content, c.embedding_json
FROM rag_chunks c
JOIN rag_documents d ON d.id = c.document_id
WHERE d.source_type=@source;";
        cmd.Parameters.AddWithValue("@source", sourceType);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var chunkId = reader.GetInt64(0);
            var st = reader.GetString(1);
            var title = reader.IsDBNull(2) ? null : reader.GetString(2);
            var uri = reader.IsDBNull(3) ? null : reader.GetString(3);
            var path = reader.IsDBNull(4) ? null : reader.GetString(4);
            var content = reader.GetString(5);
            var embJson = reader.GetString(6);
            var emb = JsonSerializer.Deserialize<float[]>(embJson, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? Array.Empty<float>();

            rows.Add(new RagChunkRow(chunkId, st, title, uri, path, content, emb));
        }

        return rows;
    }

    public async Task<List<RagChunkRow>> GetAllChunksAsync(string sourceType, int limit, CancellationToken ct)
    {
        var rows = new List<RagChunkRow>();
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
SELECT c.id, d.source_type, d.title, d.uri, d.path, c.content, c.embedding_json
FROM rag_chunks c
JOIN rag_documents d ON d.id = c.document_id
WHERE d.source_type=@source
ORDER BY c.id DESC
LIMIT @lim;";
        cmd.Parameters.AddWithValue("@source", sourceType);
        cmd.Parameters.AddWithValue("@lim", Math.Max(1, limit));

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var chunkId = reader.GetInt64(0);
            var st = reader.GetString(1);
            var title = reader.IsDBNull(2) ? null : reader.GetString(2);
            var uri = reader.IsDBNull(3) ? null : reader.GetString(3);
            var path = reader.IsDBNull(4) ? null : reader.GetString(4);
            var content = reader.GetString(5);
            var embJson = reader.GetString(6);
            var emb = JsonSerializer.Deserialize<float[]>(embJson, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? Array.Empty<float>();

            rows.Add(new RagChunkRow(chunkId, st, title, uri, path, content, emb));
        }

        return rows;
    }

    public async Task<List<RagChunkRow>> GetChunksByPathPrefixAsync(string sourceType, string pathPrefix, CancellationToken ct)
    {
        var rows = new List<RagChunkRow>();
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
SELECT c.id, d.source_type, d.title, d.uri, d.path, c.content, c.embedding_json
FROM rag_chunks c
JOIN rag_documents d ON d.id = c.document_id
WHERE d.source_type=@source
  AND d.path LIKE CONCAT(@prefix, '%');";
        cmd.Parameters.AddWithValue("@source", sourceType);
        cmd.Parameters.AddWithValue("@prefix", pathPrefix);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var chunkId = reader.GetInt64(0);
            var st = reader.GetString(1);
            var title = reader.IsDBNull(2) ? null : reader.GetString(2);
            var uri = reader.IsDBNull(3) ? null : reader.GetString(3);
            var path = reader.IsDBNull(4) ? null : reader.GetString(4);
            var content = reader.GetString(5);
            var embJson = reader.GetString(6);
            var emb = JsonSerializer.Deserialize<float[]>(embJson, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? Array.Empty<float>();

            rows.Add(new RagChunkRow(chunkId, st, title, uri, path, content, emb));
        }

        return rows;
    }

    public async Task<List<RagChunkRow>> GetChunksByCourseTokenAsync(string sourceType, string token, CancellationToken ct)
    {
        var rows = new List<RagChunkRow>();
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
SELECT c.id, d.source_type, d.title, d.uri, d.path, c.content, c.embedding_json
FROM rag_chunks c
JOIN rag_documents d ON d.id = c.document_id
WHERE d.source_type=@source
  AND (
    (d.path IS NOT NULL AND d.path LIKE CONCAT('%', @token, '%'))
    OR (d.title IS NOT NULL AND d.title LIKE CONCAT('%', @token, '%'))
  );";
        cmd.Parameters.AddWithValue("@source", sourceType);
        cmd.Parameters.AddWithValue("@token", token);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var chunkId = reader.GetInt64(0);
            var st = reader.GetString(1);
            var title = reader.IsDBNull(2) ? null : reader.GetString(2);
            var uri = reader.IsDBNull(3) ? null : reader.GetString(3);
            var path = reader.IsDBNull(4) ? null : reader.GetString(4);
            var content = reader.GetString(5);
            var embJson = reader.GetString(6);
            var emb = JsonSerializer.Deserialize<float[]>(embJson, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? Array.Empty<float>();

            rows.Add(new RagChunkRow(chunkId, st, title, uri, path, content, emb));
        }

        return rows;
    }

    public async Task<List<RagChunkRow>> GetChunksByCourseTokenAsync(string sourceType, string token, int limit, CancellationToken ct)
    {
        var rows = new List<RagChunkRow>();
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
SELECT c.id, d.source_type, d.title, d.uri, d.path, c.content, c.embedding_json
FROM rag_chunks c
JOIN rag_documents d ON d.id = c.document_id
WHERE d.source_type=@source
  AND (
    (d.path IS NOT NULL AND d.path LIKE CONCAT('%', @token, '%'))
    OR (d.title IS NOT NULL AND d.title LIKE CONCAT('%', @token, '%'))
  )
ORDER BY c.id DESC
LIMIT @lim;";
        cmd.Parameters.AddWithValue("@source", sourceType);
        cmd.Parameters.AddWithValue("@token", token);
        cmd.Parameters.AddWithValue("@lim", Math.Max(1, limit));

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var chunkId = reader.GetInt64(0);
            var st = reader.GetString(1);
            var title = reader.IsDBNull(2) ? null : reader.GetString(2);
            var uri = reader.IsDBNull(3) ? null : reader.GetString(3);
            var path = reader.IsDBNull(4) ? null : reader.GetString(4);
            var content = reader.GetString(5);
            var embJson = reader.GetString(6);
            var emb = JsonSerializer.Deserialize<float[]>(embJson, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? Array.Empty<float>();

            rows.Add(new RagChunkRow(chunkId, st, title, uri, path, content, emb));
        }

        return rows;
    }

    public async Task<List<RagChunkRow>> GetChunksByCourseTokenAndKeywordAsync(string sourceType, string token, string keyword, CancellationToken ct)
    {
        var rows = new List<RagChunkRow>();
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
SELECT c.id, d.source_type, d.title, d.uri, d.path, c.content, c.embedding_json
FROM rag_chunks c
JOIN rag_documents d ON d.id = c.document_id
WHERE d.source_type=@source
  AND (
    (d.path IS NOT NULL AND d.path LIKE CONCAT('%', @token, '%'))
    OR (d.title IS NOT NULL AND d.title LIKE CONCAT('%', @token, '%'))
  )
  AND (
    (d.path IS NOT NULL AND d.path LIKE CONCAT('%', @kw, '%'))
    OR (d.title IS NOT NULL AND d.title LIKE CONCAT('%', @kw, '%'))
    OR (c.content IS NOT NULL AND c.content LIKE CONCAT('%', @kw, '%'))
  );";
        cmd.Parameters.AddWithValue("@source", sourceType);
        cmd.Parameters.AddWithValue("@token", token);
        cmd.Parameters.AddWithValue("@kw", keyword);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var chunkId = reader.GetInt64(0);
            var st = reader.GetString(1);
            var title = reader.IsDBNull(2) ? null : reader.GetString(2);
            var uri = reader.IsDBNull(3) ? null : reader.GetString(3);
            var path = reader.IsDBNull(4) ? null : reader.GetString(4);
            var content = reader.GetString(5);
            var embJson = reader.GetString(6);
            var emb = JsonSerializer.Deserialize<float[]>(embJson, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? Array.Empty<float>();

            rows.Add(new RagChunkRow(chunkId, st, title, uri, path, content, emb));
        }

        return rows;
    }

    public async Task<List<RagChunkRow>> GetChunksByCourseTokenAndKeywordAsync(string sourceType, string token, string keyword, int limit, CancellationToken ct)
    {
        var rows = new List<RagChunkRow>();
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
SELECT c.id, d.source_type, d.title, d.uri, d.path, c.content, c.embedding_json
FROM rag_chunks c
JOIN rag_documents d ON d.id = c.document_id
WHERE d.source_type=@source
  AND (
    (d.path IS NOT NULL AND d.path LIKE CONCAT('%', @token, '%'))
    OR (d.title IS NOT NULL AND d.title LIKE CONCAT('%', @token, '%'))
  )
  AND (
    (d.path IS NOT NULL AND d.path LIKE CONCAT('%', @kw, '%'))
    OR (d.title IS NOT NULL AND d.title LIKE CONCAT('%', @kw, '%'))
    OR (c.content IS NOT NULL AND c.content LIKE CONCAT('%', @kw, '%'))
  )
ORDER BY c.id DESC
LIMIT @lim;";
        cmd.Parameters.AddWithValue("@source", sourceType);
        cmd.Parameters.AddWithValue("@token", token);
        cmd.Parameters.AddWithValue("@kw", keyword);
        cmd.Parameters.AddWithValue("@lim", Math.Max(1, limit));

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var chunkId = reader.GetInt64(0);
            var st = reader.GetString(1);
            var title = reader.IsDBNull(2) ? null : reader.GetString(2);
            var uri = reader.IsDBNull(3) ? null : reader.GetString(3);
            var path = reader.IsDBNull(4) ? null : reader.GetString(4);
            var content = reader.GetString(5);
            var embJson = reader.GetString(6);
            var emb = JsonSerializer.Deserialize<float[]>(embJson, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? Array.Empty<float>();

            rows.Add(new RagChunkRow(chunkId, st, title, uri, path, content, emb));
        }

        return rows;
    }

    public async Task ClearSourceAsync(string sourceType, CancellationToken ct)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        // Cascades to rag_chunks via FK.
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"DELETE FROM rag_documents WHERE source_type=@source;";
        cmd.Parameters.AddWithValue("@source", sourceType);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}

