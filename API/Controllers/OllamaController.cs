using System.Text.Json;
using API.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace API.Controllers;

[ApiController]
[Route("api/ollama")]
public sealed class OllamaController : ControllerBase
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly OllamaOptions _options;

    public OllamaController(IHttpClientFactory httpClientFactory, IOptions<OllamaOptions> options)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
    }

    [HttpGet("models")]
    public async Task<IActionResult> Models(CancellationToken ct)
    {
        var client = _httpClientFactory.CreateClient();
        client.BaseAddress = new Uri(_options.BaseUrl.TrimEnd('/'));

        using var res = await client.GetAsync("/api/tags", ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
        {
            return StatusCode((int)res.StatusCode, text);
        }

        // Split into chat vs embedding models (simple heuristics).
        // Ollama doesn't label embeddings explicitly in tags.
        using var doc = JsonDocument.Parse(text);
        var models = doc.RootElement.GetProperty("models").EnumerateArray()
            .Select(m => m.GetProperty("name").GetString() ?? "")
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var embedding = models
            .Where(n => n.Contains("embed", StringComparison.OrdinalIgnoreCase) ||
                        n.StartsWith("nomic-embed-text", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var chat = models.Except(embedding, StringComparer.OrdinalIgnoreCase).ToList();

        return Ok(new { chatModels = chat, embeddingModels = embedding, allModels = models });
    }
}

