namespace API.Services;

public sealed class AnthropicOptions
{
    public string ApiKey { get; set; } = "";
    // Use a dated model ID by default to avoid "latest" alias not enabled on some accounts.
    public string Model { get; set; } = "claude-3-5-haiku-20241022";
    public string BaseUrl { get; set; } = "https://api.anthropic.com";
}

