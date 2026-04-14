namespace API.Services;

public sealed class OllamaOptions
{
    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string Model { get; set; } = "llama3.1";
    public string EmbeddingModel { get; set; } = "nomic-embed-text";
}

