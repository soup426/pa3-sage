using Microsoft.Extensions.Options;

namespace API.Services;

public sealed class NotesAutoReindexService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<NotesAutoReindexService> _logger;
    private readonly RagOptions _options;
    private int _running;

    public NotesAutoReindexService(
        IServiceScopeFactory scopeFactory,
        IOptions<RagOptions> options,
        ILogger<NotesAutoReindexService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.AutoReindexEnabled)
        {
            _logger.LogInformation("Auto reindex disabled.");
            return;
        }

        var hours = _options.AutoReindexHours <= 0 ? 24 : _options.AutoReindexHours;
        var period = TimeSpan.FromHours(hours);

        // Small startup delay so we don't compete with container warmup / DB migrations.
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        _logger.LogInformation("Auto reindex enabled: every {Hours}h.", hours);

        using var timer = new PeriodicTimer(period);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Auto reindex failed.");
            }

            try
            {
                await timer.WaitForNextTickAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1)
        {
            _logger.LogWarning("Auto reindex skipped (already running).");
            return;
        }

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<RagRepository>();
            var indexer = scope.ServiceProvider.GetRequiredService<NotesIndexer>();

            var sw = System.Diagnostics.Stopwatch.StartNew();
            _logger.LogInformation("Auto reindex starting.");
            await repo.ClearSourceAsync("notes", ct);
            var count = await indexer.IndexAllAsync(ct);
            sw.Stop();
            _logger.LogInformation("Auto reindex complete: {Count} docs in {Ms}ms.", count, sw.ElapsedMilliseconds);
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }
}

