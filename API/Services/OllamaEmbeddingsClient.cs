using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace API.Services;

public sealed class OllamaEmbeddingsClient
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly OllamaOptions _options;

    public OllamaEmbeddingsClient(IHttpClientFactory httpClientFactory, IOptions<OllamaOptions> options)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
    }

    public async Task<float[]> EmbedAsync(string text, CancellationToken ct)
    {
        var client = _httpClientFactory.CreateClient();
        client.BaseAddress = new Uri(_options.BaseUrl.TrimEnd('/'));

        var payload = new
        {
            model = _options.EmbeddingModel,
            prompt = text
        };

        var body = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var res = await client.PostAsync("/api/embeddings", body, ct);
        var resText = await res.Content.ReadAsStringAsync(ct);

        if (!res.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Ollama embeddings error ({(int)res.StatusCode}): {resText}");
        }

        var parsed = JsonSerializer.Deserialize<OllamaEmbeddingsResponse>(resText, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        return parsed?.Embedding ?? throw new InvalidOperationException("Ollama embeddings response missing embedding.");
    }

    private sealed class OllamaEmbeddingsResponse
    {
        public float[]? Embedding { get; set; }
    }
}

