namespace API.Models;

public sealed class ChatResponse
{
    public string Message { get; set; } = "";
    public List<Citation> Citations { get; set; } = new();

    public string ProviderUsed { get; set; } = "";
    public string? ModelUsed { get; set; }
    public int ToolCallsUsed { get; set; }
    public int LatencyMs { get; set; }
}

