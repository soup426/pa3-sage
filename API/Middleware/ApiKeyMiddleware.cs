namespace API.Middleware;

public sealed class ApiKeyMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IConfiguration _config;

    public ApiKeyMiddleware(RequestDelegate next, IConfiguration config)
    {
        _next = next;
        _config = config;
    }

    public async Task Invoke(HttpContext context)
    {
        // Allow CORS preflight without auth.
        if (HttpMethods.IsOptions(context.Request.Method))
        {
            await _next(context);
            return;
        }

        // Allow health checks without auth.
        var path = context.Request.Path.Value ?? "";
        if (path.StartsWith("/api/health", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        var requiredKey = _config["Security:ApiKey"];
        if (string.IsNullOrWhiteSpace(requiredKey))
        {
            // If no key is configured, don't block (dev convenience).
            await _next(context);
            return;
        }

        if (!context.Request.Headers.TryGetValue("X-PA3-API-Key", out var provided) ||
            string.IsNullOrWhiteSpace(provided) ||
            !string.Equals(provided.ToString(), requiredKey, StringComparison.Ordinal))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync("{\"error\":{\"code\":\"unauthorized\",\"message\":\"Missing or invalid API key.\"}}");
            return;
        }

        await _next(context);
    }
}

