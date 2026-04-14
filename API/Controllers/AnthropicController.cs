using API.Services;
using Microsoft.AspNetCore.Mvc;

namespace API.Controllers;

[ApiController]
[Route("api/anthropic")]
public sealed class AnthropicController : ControllerBase
{
    private readonly AnthropicLlmClient _anthropic;

    public AnthropicController(AnthropicLlmClient anthropic)
    {
        _anthropic = anthropic;
    }

    [HttpGet("models")]
    public async Task<IActionResult> Models(CancellationToken ct)
    {
        try
        {
            var raw = await _anthropic.ListModelsRawAsync(ct);
            return Content(raw, "application/json");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("API key", StringComparison.OrdinalIgnoreCase))
        {
            // Keep the UI responsive when Anthropic isn't configured.
            // The client expects { data: [{ id: "..." }] } shape.
            return Ok(new
            {
                data = Array.Empty<object>(),
                error = new { code = "anthropic_not_configured", message = ex.Message }
            });
        }
    }
}

