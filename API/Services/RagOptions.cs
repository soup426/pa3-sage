namespace API.Services;

public sealed class RagOptions
{
    public string ObsidianNotesPath { get; set; } = "/home/soup/Documents/Notes";
    public int TopK { get; set; } = 6;

    // Background note reindexing (useful when notes are on a NAS and change over time).
    public bool AutoReindexEnabled { get; set; } = false;
    public int AutoReindexHours { get; set; } = 24;

    public int WebMaxUrls { get; set; } = 3;
    public int WebMaxChunksPerUrl { get; set; } = 6;

    // Web search provider (SearXNG). Keep configurable for homelab/container deployment.
    public string WebSearchBaseUrl { get; set; } = "http://localhost:8080";

    // Hard cap to avoid downloading huge pages into memory.
    public int WebMaxFetchBytes { get; set; } = 200_000;

    // Caps note chunks we score per query to keep latency predictable.
    public int NotesMaxCandidates { get; set; } = 2000;
}

