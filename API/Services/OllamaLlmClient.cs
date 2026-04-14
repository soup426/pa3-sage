using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace API.Services;

public sealed class OllamaLlmClient : ILlmClient
{
    public string ProviderName => "ollama";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly OllamaOptions _options;

    public OllamaLlmClient(IHttpClientFactory httpClientFactory, IOptions<OllamaOptions> options)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
    }

    public async Task<LlmResult> SendAsync(LlmRequest request, CancellationToken ct)
    {
        var client = _httpClientFactory.CreateClient();
        client.BaseAddress = new Uri(_options.BaseUrl.TrimEnd('/'));

        var selectedModel = string.IsNullOrWhiteSpace(request.Model) ? _options.Model : request.Model;
        if (selectedModel.Contains("embed", StringComparison.OrdinalIgnoreCase) ||
            selectedModel.StartsWith("nomic-embed-text", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Selected Ollama model '{selectedModel}' looks like an embedding model; pick a chat model (e.g. llama3.1:8b).");
        }

        var payload = new
        {
            model = selectedModel,
            stream = false,
            messages = BuildMessages(request),
        };

        var body = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var res = await client.PostAsync("/api/chat", body, ct);
        var resText = await res.Content.ReadAsStringAsync(ct);

        if (!res.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Ollama error ({(int)res.StatusCode}): {resText}");
        }

        var parsed = JsonSerializer.Deserialize<OllamaChatResponse>(resText, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
        var text = parsed?.Message?.Content ?? "";
        if (string.IsNullOrWhiteSpace(text))
        {
            text = "(empty response)";
        }

        return new LlmResult { Text = text };
    }

    private static object[] BuildMessages(LlmRequest request)
    {
        var list = new List<object>();
        if (!string.IsNullOrWhiteSpace(request.System))
        {
            list.Add(new { role = "system", content = request.System });
        }

        foreach (var m in request.Messages)
        {
            list.Add(new { role = m.Role, content = m.Content });
        }

        return list.ToArray();
    }

    private sealed class OllamaChatResponse
    {
        public OllamaMessage? Message { get; set; }
    }

    private sealed class OllamaMessage
    {
        public string? Role { get; set; }
        public string? Content { get; set; }
    }
}

