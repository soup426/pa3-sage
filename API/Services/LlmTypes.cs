namespace API.Services;

public sealed record LlmMessage(string Role, string Content);

public sealed class LlmRequest
{
    public string? Provider { get; init; }
    public string? Model { get; init; } // optional model override
    public string? System { get; init; }
    public List<LlmMessage> Messages { get; init; } = new();

    // Optional: tool/function calling (provider-specific wiring inside ILlmClient impls)
    public List<LlmToolDefinition> Tools { get; init; } = new();

    // Tool results for providers that support tool_result messages (Anthropic).
    public List<LlmToolResult> ToolResults { get; init; } = new();

    // For providers like Anthropic that require the preceding tool_use blocks
    // to appear in the conversation before tool_result blocks.
    public List<LlmToolCall> ToolUses { get; init; } = new();
}

public sealed class LlmResult
{
    public required string Text { get; init; }

    // If the provider requests tool execution, it lands here.
    public List<LlmToolCall> ToolCalls { get; init; } = new();
}

public sealed class LlmToolDefinition
{
    public required string Name { get; init; }
    public required string Description { get; init; }

    // JSON schema for args. Keep it simple: object with properties.
    public required string JsonSchema { get; init; }
}

public sealed class LlmToolCall
{
    public string? Id { get; init; } // provider-specific tool_use id (Anthropic)
    public required string Name { get; init; }
    public required string ArgumentsJson { get; init; }
}

public sealed class LlmToolResult
{
    public required string ToolUseId { get; init; }
    public required string Content { get; init; }
}

