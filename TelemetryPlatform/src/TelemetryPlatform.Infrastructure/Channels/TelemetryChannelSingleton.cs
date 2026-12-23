using System.Diagnostics;
using System.Threading.Channels;
using TelemetryPlatform.Domain.Interfaces;
using TelemetryPlatform.Domain.ValueObjects;
using Microsoft.Extensions.Options;

namespace TelemetryPlatform.Infrastructure.Channels;

/// <summary>Configuration for the telemetry channel.</summary>
public sealed class TelemetryChannelOptions
{
    public const string SectionName = "TelemetryChannel";

    /// <summary>
    /// Maximum number of unprocessed TelemetryPoints the channel will buffer.
    ///
    /// Sizing guidance:
    ///   At 1 000 packets/sec, a capacity of 8 192 gives about 8 s of headroom
    ///   before the oldest points start being dropped.
    /// </summary>
    public int Capacity { get; set; } = 8192;

    /// <summary>
    /// Behaviour when the channel is full.
    ///
    /// TRADEOFFS:
    ///   DropOldest (default): Discards oldest buffered points when full.
    ///     PRO: Writers never block.
    ///     PRO: Always preserves the freshest sensor data.
    ///     CON: Old data is lost during sustained overload (counted in TotalDropped).
    ///
    ///   Wait: Not supported here; writers call TryWrite and must never block.
    ///
    ///   DropWrite: Discards the INCOMING point when full.
    ///
    /// DECISION: DropOldest — in real-time telemetry, fresh data beats historical data.
    /// </summary>
    public BoundedChannelFullMode FullMode { get; set; } = BoundedChannelFullMode.DropOldest;
}

/// <summary>
/// Singleton wrapper around a bounded <see cref="Channel{T}"/>.
///
/// Writers: the in-process simulation, the load test and (if enabled) the SignalR hub.
/// Reader:  TelemetryProcessingWorker (single reader).
///
/// Each item carries the <see cref="Stopwatch.GetTimestamp"/> value of the moment it
/// was enqueued, so the worker can measure enqueue-to-broadcast latency.
/// </summary>
public sealed class TelemetryChannelSingleton : ITelemetryChannel
{
    private readonly Channel<QueuedPoint> _channel;

    // Metrics (thread-safe via Interlocked)
    private long _totalWritten;
    private long _totalDropped;

    public TelemetryChannelSingleton(IOptions<TelemetryChannelOptions> options)
    {
        var opts = options.Value;

        _channel = Channel.CreateBounded<QueuedPoint>(
            new BoundedChannelOptions(Math.Max(1, opts.Capacity))
            {
                FullMode = opts.FullMode,
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false,
            },
            // With DropOldest/DropNewest, TryWrite still returns true and the
            // channel silently discards an item; this callback counts those drops.
            itemDropped: _ => Interlocked.Increment(ref _totalDropped));
    }

    /// <inheritdoc/>
    public bool TryWrite(TelemetryPoint point)
    {
        bool written = _channel.Writer.TryWrite(new QueuedPoint(point, Stopwatch.GetTimestamp()));
        if (written)
            Interlocked.Increment(ref _totalWritten);
        else
            Interlocked.Increment(ref _totalDropped);
        return written;
    }

    /// <inheritdoc/>
    public ValueTask<bool> WaitToReadAsync(CancellationToken cancellationToken = default) =>
        _channel.Reader.WaitToReadAsync(cancellationToken);

    /// <inheritdoc/>
    public bool TryRead(out TelemetryPoint point) => TryRead(out point, out _);

    /// <inheritdoc/>
    public bool TryRead(out TelemetryPoint point, out long enqueuedTimestamp)
    {
        if (_channel.Reader.TryRead(out var item))
        {
            point = item.Point;
            enqueuedTimestamp = item.EnqueuedTimestamp;
            return true;
        }

        point = default;
        enqueuedTimestamp = 0;
        return false;
    }

    /// <inheritdoc/>
    public int ApproximateCount => _channel.Reader.Count;

    /// <summary>Total packets accepted by the channel since startup.</summary>
    public long TotalWritten => Interlocked.Read(ref _totalWritten);

    /// <summary>Total packets dropped (channel full) since startup.</summary>
    public long TotalDropped => Interlocked.Read(ref _totalDropped);

    /// <summary>Signal channel completion on graceful shutdown.</summary>
    public void Complete() => _channel.Writer.TryComplete();

    private readonly record struct QueuedPoint(TelemetryPoint Point, long EnqueuedTimestamp);
}
