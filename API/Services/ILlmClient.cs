namespace API.Services;

public interface ILlmClient
{
    string ProviderName { get; }
    Task<LlmResult> SendAsync(LlmRequest request, CancellationToken ct);
}

