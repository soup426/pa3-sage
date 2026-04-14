var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        var origins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
        if (origins.Length > 0)
        {
            policy.WithOrigins(origins)
                .AllowAnyHeader()
                .AllowAnyMethod();
        }
        else if (builder.Environment.IsDevelopment())
        {
            policy.AllowAnyOrigin()
                .AllowAnyHeader()
                .AllowAnyMethod();
        }
    });
});

builder.Services.Configure<API.Services.AnthropicOptions>(builder.Configuration.GetSection("Anthropic"));
builder.Services.Configure<API.Services.OllamaOptions>(builder.Configuration.GetSection("Ollama"));
builder.Services.Configure<API.Services.RagOptions>(builder.Configuration.GetSection("Rag"));

builder.Services.AddHttpClient();

builder.Services.AddScoped<API.Services.LlmService>();
builder.Services.AddScoped<API.Services.ILlmClient, API.Services.AnthropicLlmClient>();
builder.Services.AddScoped<API.Services.ILlmClient, API.Services.OllamaLlmClient>();
builder.Services.AddScoped<API.Services.AnthropicLlmClient>();

builder.Services.AddScoped<API.Services.OllamaEmbeddingsClient>();
builder.Services.AddScoped<API.Services.RagRepository>();
builder.Services.AddScoped<API.Services.NotesIndexer>();
builder.Services.AddScoped<API.Services.RagService>();
builder.Services.AddScoped<API.Services.WebRetriever>();
builder.Services.AddScoped<API.Services.ToolRouter>();

builder.Services.AddHostedService<API.Services.NotesAutoReindexService>();

var app = builder.Build();

// Configure the HTTP request pipeline.

app.UseCors();

app.UseMiddleware<API.Middleware.ApiKeyMiddleware>();

app.UseMiddleware<API.Middleware.ErrorHandlingMiddleware>();

app.UseAuthorization();

app.MapControllers();

app.Run();
