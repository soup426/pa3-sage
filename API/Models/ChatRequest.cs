namespace API.Models;

public sealed class ChatRequest
{
    public string Message { get; set; } = "";

    // "anthropic" | "ollama"
    public string? LlmProvider { get; set; }

    // Optional model override per request (e.g. "claude-3-5-haiku-20241022" or "llama3.1:8b")
    public string? LlmModel { get; set; }

    public bool UseRag { get; set; } = true;

    public bool IncludeInternet { get; set; } = false;
}

