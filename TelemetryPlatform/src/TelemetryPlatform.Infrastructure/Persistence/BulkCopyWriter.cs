using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TelemetryPlatform.Domain.Entities;
using TelemetryPlatform.Domain.Interfaces;
using TelemetryPlatform.Domain.ValueObjects;

namespace TelemetryPlatform.Infrastructure.Persistence;

/// <summary>
/// Background service that batches sampled points and writes them with PostgreSQL
/// binary COPY (via <see cref="ITelemetryRepository"/>).
///
/// Keeps database latency off the processing thread: <see cref="Enqueue"/> is a
/// non-blocking TryWrite into a bounded buffer. A batch is flushed when it reaches
/// <see cref="PersistenceOptions.MaxBatchSize"/> or every
/// <see cref="PersistenceOptions.FlushIntervalMilliseconds"/>, whichever comes first.
///
/// If the database is unreachable the batch is dropped (logged, rate limited) and the
/// app keeps running; the schema is (re)created before the next successful write.
/// </summary>
public sealed class BulkCopyWriter : BackgroundService, ITelemetrySink
{
    private static readonly TimeSpan ErrorLogInterval = TimeSpan.FromSeconds(30);

    private readonly ITelemetryRepository _repository;
    private readonly PersistenceStatus _status;
    private readonly ILogger<BulkCopyWriter> _logger;
    private readonly Channel<SensorReading> _channel;
    private readonly int _maxBatchSize;
    private readonly TimeSpan _flushInterval;

    private bool _schemaReady;
    private long _lastErrorLogTicks;
    private int _suppressedErrors;
    private long _bufferDropped;

    public BulkCopyWriter(
        ITelemetryRepository repository,
        PersistenceStatus status,
        IOptions<PersistenceOptions> options,
        ILogger<BulkCopyWriter> logger)
    {
        _repository = repository;
        _status = status;
        _logger = logger;

        var opts = options.Value;
        _maxBatchSize = Math.Max(1, opts.MaxBatchSize);
        _flushInterval = TimeSpan.FromMilliseconds(Math.Max(10, opts.FlushIntervalMilliseconds));

        _channel = Channel.CreateBounded<SensorReading>(
            new BoundedChannelOptions(Math.Max(1, opts.BufferCapacity))
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false,
            },
            itemDropped: _ => Interlocked.Increment(ref _bufferDropped));
    }

    /// <summary>Points dropped because the write buffer was full.</summary>
    public long BufferDropped => Interlocked.Read(ref _bufferDropped);

    /// <summary>Enqueues a point for batch persistence. Non-blocking.</summary>
    public void Enqueue(TelemetryPoint point)
    {
        _channel.Writer.TryWrite(new SensorReading
        {
            TimestampMs = point.Timestamp,
            SensorId = point.SensorId,
            Value = point.Value,
            Flags = point.Flags,
        });
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "BulkCopyWriter started (batch up to {Batch}, flush every {Flush} ms).",
            _maxBatchSize, (int)_flushInterval.TotalMilliseconds);

        await TryEnsureSchemaAsync(stoppingToken).ConfigureAwait(false);

        var batch = new List<SensorReading>(Math.Min(_maxBatchSize, 4096));
        using var timer = new PeriodicTimer(_flushInterval);

        Task<bool>? readTask = null;
        Task<bool>? timerTask = null;

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                readTask ??= _channel.Reader.WaitToReadAsync(stoppingToken).AsTask();
                timerTask ??= timer.WaitForNextTickAsync(stoppingToken).AsTask();

                await Task.WhenAny(readTask, timerTask).ConfigureAwait(false);

                // Drain up to the batch size; flush full batches straight away.
                while (_channel.Reader.TryRead(out var reading))
                {
                    batch.Add(reading);
                    if (batch.Count >= _maxBatchSize)
                        await FlushBatchAsync(batch, stoppingToken).ConfigureAwait(false);
                }

                if (timerTask.IsCompleted)
                {
                    await timerTask.ConfigureAwait(false); // surfaces cancellation
                    timerTask = null;
                    if (batch.Count > 0)
                        await FlushBatchAsync(batch, stoppingToken).ConfigureAwait(false);
                }

                if (readTask.IsCompleted)
                {
                    if (!await readTask.ConfigureAwait(false)) break; // channel completed
                    readTask = null;
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }

        // Final drain on shutdown so a stop does not lose the last partial batch.
        while (_channel.Reader.TryRead(out var reading))
        {
            batch.Add(reading);
            if (batch.Count >= _maxBatchSize)
                await FlushBatchAsync(batch, CancellationToken.None).ConfigureAwait(false);
        }
        if (batch.Count > 0)
            await FlushBatchAsync(batch, CancellationToken.None).ConfigureAwait(false);

        _logger.LogInformation("BulkCopyWriter stopped. Rows written: {Rows}.", _status.RowsWritten);
    }

    private async Task<bool> TryEnsureSchemaAsync(CancellationToken ct)
    {
        if (_schemaReady) return true;
        try
        {
            await _repository.EnsureSchemaAsync(ct).ConfigureAwait(false);
            _schemaReady = true;
            _status.MarkHealthy();
            _logger.LogInformation("Database schema is ready.");
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _status.MarkError();
            LogThrottled(ex, "Could not create the database schema; will retry on the next batch.");
            return false;
        }
    }

    private async Task FlushBatchAsync(List<SensorReading> batch, CancellationToken ct)
    {
        try
        {
            if (!await TryEnsureSchemaAsync(ct).ConfigureAwait(false))
                return; // batch is dropped below

            int rows = await _repository.BulkInsertAsync(batch, ct).ConfigureAwait(false);
            _status.MarkWritten(rows);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _status.MarkError();
            _schemaReady = false; // re-check the schema next time (e.g. table dropped, DB reset)
            LogThrottled(ex, $"Failed to write a batch of {batch.Count} rows; batch dropped.");
        }
        finally
        {
            // Always clear: a failed batch is dropped to bound memory use.
            batch.Clear();
        }
    }

    private void LogThrottled(Exception ex, string message)
    {
        long now = Environment.TickCount64;
        long last = Interlocked.Read(ref _lastErrorLogTicks);
        if (last != 0 && now - last < ErrorLogInterval.TotalMilliseconds)
        {
            Interlocked.Increment(ref _suppressedErrors);
            return;
        }

        int suppressed = Interlocked.Exchange(ref _suppressedErrors, 0);
        Interlocked.Exchange(ref _lastErrorLogTicks, now);
        _logger.LogError(ex, "{Message} ({Suppressed} similar errors suppressed since the last log.)",
            message, suppressed);
    }
}
