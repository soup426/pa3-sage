namespace API.Services;

public sealed class LlmService
{
    private readonly IReadOnlyDictionary<string, ILlmClient> _clients;

    public LlmService(IEnumerable<ILlmClient> clients)
    {
        _clients = clients.ToDictionary(
            c => c.ProviderName.Trim().ToLowerInvariant(),
            c => c
        );
    }

    public Task<LlmResult> SendAsync(LlmRequest request, CancellationToken ct)
    {
        var provider = (request.Provider ?? "ollama").Trim().ToLowerInvariant();
        if (!_clients.TryGetValue(provider, out var client))
        {
            throw new InvalidOperationException($"Unknown LLM provider '{provider}'.");
        }

        return client.SendAsync(request, ct);
    }
}

