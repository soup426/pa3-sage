using API.Models;
using API.Services;
using Microsoft.AspNetCore.Mvc;

namespace API.Controllers;

[ApiController]
[Route("api/chat")]
public sealed class ChatController : ControllerBase
{
    private readonly LlmService _llm;
    private readonly RagService _rag;
    private readonly ToolRouter _tools;

    public ChatController(LlmService llm, RagService rag, ToolRouter tools)
    {
        _llm = llm;
        _rag = rag;
        _tools = tools;
    }

    [HttpPost]
    public async Task<ActionResult<ChatResponse>> Chat([FromBody] ChatRequest request, CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        if (string.IsNullOrWhiteSpace(request.Message))
        {
            return BadRequest(new { error = new { code = "bad_request", message = "Message is required." } });
        }

        var provider = string.IsNullOrWhiteSpace(request.LlmProvider) ? "ollama" : request.LlmProvider.Trim().ToLowerInvariant();
        var model = string.IsNullOrWhiteSpace(request.LlmModel) ? null : request.LlmModel.Trim();
        var toolCallsUsed = 0;

        var citations = new List<Citation>();
        var ragContext = "";

        // Don't waste retrieval on meta questions; answer directly.
        var isMeta = IsMetaQuestion(request.Message);

        if (request.UseRag && !isMeta)
        {
            var courseToken = InferCourseToken(request.Message);
            var keyword = InferNoteKeyword(request.Message);
            var ctx = await _rag.GetNotesContextAsync(request.Message, courseToken, keyword, ct);
            ragContext = ctx.Context;
            citations = ctx.Citations;
        }

        // Internet RAG can be enabled independently of notes RAG.
        if (request.IncludeInternet && !isMeta)
        {
            var web = await _rag.GetWebContextAsync(request.Message, ct);
            if (!string.IsNullOrWhiteSpace(web.Context))
            {
                ragContext = string.IsNullOrWhiteSpace(ragContext)
                    ? web.Context
                    : ragContext + "\n\n---\n\n" + web.Context;
            }

            if (web.Citations.Count > 0)
            {
                citations.AddRange(web.Citations);
            }
        }

        var system =
            "You are a helpful assistant for a MIS-321 PA3 demo. Be concise and correct.\n" +
            "Important: In this app, RAG means Retrieval-Augmented Generation for LLMs (NOT Red/Amber/Green).\n" +
            "Do not use emojis.";
        if (!string.IsNullOrWhiteSpace(ragContext))
        {
            system += "\n\nUse the following retrieved context when relevant. If the context doesn't help, say so.\n\n" + ragContext;
        }

        // Function calling: only advertise tools that match user toggles.
        // (Also prevents the model from calling web tools when internet is "off".)
        var toolDefs = _tools.GetToolDefinitions(
            allowNotes: request.UseRag && !isMeta,
            allowWeb: request.IncludeInternet && !isMeta
        );

        var messages = new List<LlmMessage> { new("user", request.Message) };
        var toolResults = new List<LlmToolResult>();
        var toolUses = new List<LlmToolCall>();

        LlmResult result;
        for (var i = 0; i < 3; i++)
        {
            result = await _llm.SendAsync(new LlmRequest
            {
                Provider = provider,
                Model = model,
                System = system,
                Messages = messages,
                Tools = toolDefs,
                ToolResults = toolResults,
                ToolUses = toolUses
            }, ct);

            if (result.ToolCalls.Count == 0)
            {
                sw.Stop();
                return Ok(new ChatResponse
                {
                    Message = result.Text,
                    Citations = DedupeCitations(citations),
                    ProviderUsed = provider,
                    ModelUsed = model,
                    ToolCallsUsed = toolCallsUsed,
                    LatencyMs = (int)sw.ElapsedMilliseconds
                });
            }

            toolUses = result.ToolCalls;
            toolResults = new List<LlmToolResult>();
            toolCallsUsed += result.ToolCalls.Count;

            var toolTextParts = new List<string>();
            foreach (var call in result.ToolCalls)
            {
                var toolOut = await _tools.ExecuteAsync(call, ct);
                citations.AddRange(toolOut.Citations);
                toolTextParts.Add($"[tool:{call.Name}]\n{toolOut.ToolResultText}".Trim());

                // Anthropic requires tool_use_id; if missing, we can't send a tool_result block.
                if (!string.IsNullOrWhiteSpace(call.Id))
                {
                    toolResults.Add(new LlmToolResult
                    {
                        ToolUseId = call.Id!,
                        Content = toolOut.ToolResultText
                    });
                }
            }

            var toolFollowup = string.Join("\n\n---\n\n", toolTextParts);
            if (!string.IsNullOrWhiteSpace(toolFollowup))
            {
                // Ensure every provider sees tool outputs as plain text in the conversation.
                // This also covers Anthropic edge-cases where tool_use_id was missing.
                messages.Add(new LlmMessage("user", "Tool results:\n\n" + toolFollowup + "\n\nNow answer the user's question using these results."));
            }

            // For non-Anthropic providers, we do not use tool_result protocol; clear tool blocks and continue.
            if (!string.Equals(provider, "anthropic", StringComparison.OrdinalIgnoreCase))
            {
                toolUses = new List<LlmToolCall>();
                toolResults = new List<LlmToolResult>();
                continue;
            }

            // For Anthropic, keep ToolUses/ToolResults populated for the next call.
            // If we couldn't build any tool_results (missing ids), fall back to plain-text follow-up only.
            if (toolResults.Count == 0)
            {
                toolUses = new List<LlmToolCall>();
            }
        }

        // Fallback: no clean final text.
        result = await _llm.SendAsync(new LlmRequest
        {
            Provider = provider,
            Model = model,
            System = system,
            Messages = messages,
            Tools = toolDefs
        }, ct);

        // Dedupe + cap citations for UI sanity.
        sw.Stop();
        return Ok(new ChatResponse
        {
            Message = result.Text,
            Citations = DedupeCitations(citations),
            ProviderUsed = provider,
            ModelUsed = model,
            ToolCallsUsed = toolCallsUsed,
            LatencyMs = (int)sw.ElapsedMilliseconds
        });
    }

    private static bool IsMetaQuestion(string message)
    {
        var m = message.Trim().ToLowerInvariant();
        if (m.Length == 0) return false;

        return m.Contains("can you see")
               || m.Contains("are you able to see")
               || m.Contains("what can you see")
               || m.Contains("what do you see")
               || m.Contains("what can you access")
               || m.Contains("can you access")
               || m.Contains("do you have access")
               || m.Contains("do you remember")
               || m.Contains("what do you know about me");
    }

    private static List<Citation> DedupeCitations(List<Citation> citations)
    {
        return citations
            .GroupBy(c => $"{c.SourceType}|{c.Path}|{c.Uri}|{c.Title}", StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Take(10)
            .ToList();
    }

    private static string? InferCourseToken(string message)
    {
        var m = message.ToLowerInvariant();

        if (m.Contains("mis 460") || m.Contains("mis460"))
            return "MIS 460";
        if (m.Contains("mis 321") || m.Contains("mis321"))
            return "MIS 321";
        if (m.Contains("mis 330") || m.Contains("mis330"))
            return "MIS 330";
        if (m.Contains("mis 464") || m.Contains("mis464"))
            return "MIS 464";
        if (m.Contains("cy sa") || m.Contains("cysa"))
            return "CySA";
        if (m.Contains("gba 246") || m.Contains("gba246"))
            return "GBA 246";

        return null;
    }

    private static string? InferNoteKeyword(string message)
    {
        var m = message.ToLowerInvariant();

        // High-signal note intents
        if (m.Contains("study guide")) return "Study Guide";
        if (m.Contains("studyguide")) return "Study Guide";

        return null;
    }
}

