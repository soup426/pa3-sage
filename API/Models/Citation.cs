namespace API.Models;

public sealed class Citation
{
    public string? SourceType { get; set; } // "notes" | "web" | "db"
    public string? Title { get; set; }
    public string? Uri { get; set; }
    public string? Path { get; set; }
    public string? Snippet { get; set; }
}

