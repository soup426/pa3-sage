using System.Text.Json;
using API.Models;

namespace API.Services;

public sealed class ToolRouter
{
    private readonly RagService _rag;

    public ToolRouter(RagService rag)
    {
        _rag = rag;
    }

    public List<LlmToolDefinition> GetToolDefinitions(bool allowNotes, bool allowWeb)
    {
        var defs = new List<LlmToolDefinition>();

        if (allowNotes)
        {
            defs.Add(new LlmToolDefinition
            {
                Name = "search_notes",
                Description = "Search the indexed Obsidian notes for context relevant to a query.",
                JsonSchema = """
                            {
                              "type": "object",
                              "properties": {
                                "query": { "type": "string" }
                              },
                              "required": ["query"]
                            }
                            """
            });
        }

        if (allowWeb)
        {
            defs.Add(new LlmToolDefinition
            {
                Name = "search_web",
                Description = "Search the web for context relevant to a query.",
                JsonSchema = """
                            {
                              "type": "object",
                              "properties": {
                                "query": { "type": "string" }
                              },
                              "required": ["query"]
                            }
                            """
            });
        }

        return defs;
    }

    public async Task<(string ToolResultText, List<Citation> Citations)> ExecuteAsync(LlmToolCall call, CancellationToken ct)
    {
        switch (call.Name)
        {
            case "search_notes":
            {
                var args = JsonSerializer.Deserialize<SearchArgs>(call.ArgumentsJson, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                }) ?? new SearchArgs("");

                var ctx = await _rag.GetNotesContextAsync(args.Query ?? "", courseToken: null, keyword: null, ct);
                return (ctx.Context, ctx.Citations);
            }
            case "search_web":
            {
                var args = JsonSerializer.Deserialize<SearchArgs>(call.ArgumentsJson, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                }) ?? new SearchArgs("");

                var ctx = await _rag.GetWebContextAsync(args.Query ?? "", ct);
                return (ctx.Context, ctx.Citations);
            }
            default:
                return ($"Unknown tool '{call.Name}'. No action taken.", new List<Citation>());
        }
    }

    private sealed record SearchArgs(string Query);
}

