using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace API.Services;

public sealed class AnthropicLlmClient : ILlmClient
{
    public string ProviderName => "anthropic";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly AnthropicOptions _options;

    public AnthropicLlmClient(IHttpClientFactory httpClientFactory, IOptions<AnthropicOptions> options)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
    }

    public async Task<LlmResult> SendAsync(LlmRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            throw new InvalidOperationException("Anthropic API key is not configured. Set Anthropic:ApiKey in appsettings or ANTHROPIC__APIKEY env var.");
        }

        var client = _httpClientFactory.CreateClient();
        client.BaseAddress = new Uri(_options.BaseUrl.TrimEnd('/'));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        client.DefaultRequestHeaders.Add("x-api-key", _options.ApiKey);
        client.DefaultRequestHeaders.Add("anthropic-version", "2023-06-01");

        var payload = new
        {
            model = string.IsNullOrWhiteSpace(request.Model) ? _options.Model : request.Model,
            max_tokens = 800,
            system = request.System,
            messages = BuildMessages(request),
            tools = request.Tools.Select(t => new
            {
                name = t.Name,
                description = t.Description,
                input_schema = JsonSerializer.Deserialize<object>(t.JsonSchema)
            }).ToArray()
        };

        var body = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var res = await client.PostAsync("/v1/messages", body, ct);
        var resText = await res.Content.ReadAsStringAsync(ct);

        if (!res.IsSuccessStatusCode)
        {
            if ((int)res.StatusCode == 404 && resText.Contains("\"not_found_error\"", StringComparison.OrdinalIgnoreCase))
            {
                var ids = await TryListModelIdsAsync(client, ct);
                var hint = ids.Count > 0
                    ? $"Models visible to your key (sample): {string.Join(", ", ids.Take(8))}"
                    : "Tip: call GET /api/anthropic/models to see models your key can access.";

                throw new InvalidOperationException(
                    $"Anthropic error (404): {resText}\n" +
                    $"{hint}\n" +
                    "Set ANTHROPIC__MODEL (env var) or appsettings Anthropic:Model to one of those IDs."
                );
            }

            throw new InvalidOperationException(
                $"Anthropic error ({(int)res.StatusCode}): {resText}\n" +
                "If this is a 404 model error, set ANTHROPIC__MODEL to a model your key can access."
            );
        }

        var parsed = JsonSerializer.Deserialize<AnthropicMessageResponse>(resText, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        var text = string.Join(
            "",
            (parsed?.Content ?? new List<AnthropicContentItem>())
                .Where(c => c.Type == "text" && !string.IsNullOrWhiteSpace(c.Text))
                .Select(c => c.Text)
        );
        if (string.IsNullOrWhiteSpace(text))
        {
            text = "(empty response)";
        }

        var toolCalls = parsed?.Content?
            .Where(c => c.Type == "tool_use" && !string.IsNullOrWhiteSpace(c.Name))
            .Select(c => new LlmToolCall
            {
                Id = c.Id,
                Name = c.Name!,
                ArgumentsJson = c.Input != null ? JsonSerializer.Serialize(c.Input) : "{}"
            })
            .ToList() ?? new List<LlmToolCall>();

        return new LlmResult { Text = text, ToolCalls = toolCalls };
    }

    private static object[] BuildMessages(LlmRequest request)
    {
        var list = new List<object>();

        foreach (var m in request.Messages)
        {
            list.Add(new { role = m.Role, content = m.Content });
        }

        // Anthropic requires: assistant tool_use blocks first, then user tool_result blocks.
        if (request.ToolUses.Count > 0)
        {
            var toolUseBlocks = request.ToolUses
                .Where(t => !string.IsNullOrWhiteSpace(t.Id) && !string.IsNullOrWhiteSpace(t.Name))
                .Select(t => new
                {
                    type = "tool_use",
                    id = t.Id,
                    name = t.Name,
                    input = JsonSerializer.Deserialize<object>(t.ArgumentsJson, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    })
                })
                .ToArray();

            if (toolUseBlocks.Length > 0)
            {
                list.Add(new { role = "assistant", content = toolUseBlocks });
            }
        }

        if (request.ToolResults.Count > 0)
        {
            var toolResultBlocks = request.ToolResults
                .Where(tr => !string.IsNullOrWhiteSpace(tr.ToolUseId))
                .Select(tr => new
                {
                    type = "tool_result",
                    tool_use_id = tr.ToolUseId,
                    content = tr.Content
                })
                .ToArray();

            if (toolResultBlocks.Length > 0)
            {
                list.Add(new { role = "user", content = toolResultBlocks });
            }
        }

        return list.ToArray();
    }

    public async Task<string> ListModelsRawAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            throw new InvalidOperationException("Anthropic API key is not configured. Set Anthropic:ApiKey in appsettings or ANTHROPIC__APIKEY env var.");
        }

        var client = _httpClientFactory.CreateClient();
        client.BaseAddress = new Uri(_options.BaseUrl.TrimEnd('/'));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        client.DefaultRequestHeaders.Add("x-api-key", _options.ApiKey);
        client.DefaultRequestHeaders.Add("anthropic-version", "2023-06-01");

        using var res = await client.GetAsync("/v1/models", ct);
        var resText = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Anthropic models error ({(int)res.StatusCode}): {resText}");
        }

        return resText;
    }

    private static async Task<List<string>> TryListModelIdsAsync(HttpClient client, CancellationToken ct)
    {
        try
        {
            using var res = await client.GetAsync("/v1/models", ct);
            var txt = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) return new List<string>();

            using var doc = JsonDocument.Parse(txt);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            {
                return new List<string>();
            }

            return data.EnumerateArray()
                .Select(m => m.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "")
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    private sealed class AnthropicMessageResponse
    {
        public List<AnthropicContentItem>? Content { get; set; }
    }

    private sealed class AnthropicContentItem
    {
        public string? Id { get; set; }
        public string? Type { get; set; }
        public string? Text { get; set; }
        public string? Name { get; set; }
        public object? Input { get; set; }
    }
}

