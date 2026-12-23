using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TelemetryPlatform.Domain.Interfaces;

namespace TelemetryPlatform.Infrastructure.Persistence;

/// <summary>
/// Deletes readings older than <see cref="PersistenceOptions.RetentionHours"/>,
/// every <see cref="PersistenceOptions.CleanupIntervalMinutes"/>, so the free
/// database never fills up on its own.
/// </summary>
public sealed class RetentionCleanupService : BackgroundService
{
    private readonly ITelemetryRepository _repository;
    private readonly PersistenceStatus _status;
    private readonly TimeProvider _time;
    private readonly ILogger<RetentionCleanupService> _logger;
    private readonly TimeSpan _retention;
    private readonly TimeSpan _interval;

    public RetentionCleanupService(
        ITelemetryRepository repository,
        PersistenceStatus status,
        IOptions<PersistenceOptions> options,
        TimeProvider time,
        ILogger<RetentionCleanupService> logger)
    {
        _repository = repository;
        _status = status;
        _time = time;
        _logger = logger;
        _retention = TimeSpan.FromHours(Math.Max(0.01, options.Value.RetentionHours));
        _interval = TimeSpan.FromMinutes(Math.Max(0.01, options.Value.CleanupIntervalMinutes));
    }

    public TimeSpan Retention => _retention;
    public TimeSpan Interval => _interval;

    /// <summary>Unix ms before which rows are deleted, for a given "now".</summary>
    public static long ComputeCutoffUnixMs(DateTimeOffset now, TimeSpan retention) =>
        (now - retention).ToUnixTimeMilliseconds();

    /// <summary>Runs one cleanup pass. Returns rows deleted, or -1 on failure.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        long cutoff = ComputeCutoffUnixMs(_time.GetUtcNow(), _retention);
        try
        {
            int deleted = await _repository.DeleteOlderThanAsync(cutoff, ct).ConfigureAwait(false);
            _status.MarkDeleted(deleted);
            if (deleted > 0)
                _logger.LogInformation("Retention: deleted {Rows} rows older than {Hours} h.", deleted, _retention.TotalHours);
            return deleted;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Retention cleanup failed; will retry in {Minutes} min.", _interval.TotalMinutes);
            return -1;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Retention cleanup: keep {Hours} h, run every {Minutes} min.",
            _retention.TotalHours, _interval.TotalMinutes);

        using var timer = new PeriodicTimer(_interval, _time);
        try
        {
            // First pass right away so a restart also trims old rows.
            await RunOnceAsync(stoppingToken).ConfigureAwait(false);
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
                await RunOnceAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // shutdown
        }
    }
}
