using System.Diagnostics;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TelemetryPlatform.Application.DTOs;
using TelemetryPlatform.Application.Metrics;
using TelemetryPlatform.Infrastructure.Channels;
using TelemetryPlatform.Infrastructure.Persistence;
using TelemetryPlatform.Infrastructure.SignalR;
using TelemetryPlatform.Infrastructure.Simulation;

namespace TelemetryPlatform.Infrastructure.BackgroundServices;

/// <summary>
/// Once per second, builds a <see cref="MetricsFrameDto"/> (ingest rate, latency
/// percentiles, channel depth, drops) and pushes it to dashboards as "ReceiveMetrics".
/// Also keeps the latest frame for anyone who asks (e.g. tests).
/// </summary>
public sealed class MetricsBroadcaster : BackgroundService
{
    public const string MetricsMethod = "ReceiveMetrics";

    private readonly TelemetryChannelSingleton _channel;
    private readonly PipelineMetrics _metrics;
    private readonly ConnectionTracker _connections;
    private readonly ISimulationService _simulation;
    private readonly PersistenceStatus _persistence;
    private readonly PersistenceSampler _sampler;
    private readonly IHubContext<TelemetryHub> _hub;
    private readonly ILogger<MetricsBroadcaster> _logger;

    private long _lastWritten;
    private long _lastProcessed;
    private long _lastTimestamp;

    public MetricsBroadcaster(
        TelemetryChannelSingleton channel,
        PipelineMetrics metrics,
        ConnectionTracker connections,
        ISimulationService simulation,
        PersistenceStatus persistence,
        PersistenceSampler sampler,
        IHubContext<TelemetryHub> hub,
        ILogger<MetricsBroadcaster> logger)
    {
        _channel = channel;
        _metrics = metrics;
        _connections = connections;
        _simulation = simulation;
        _persistence = persistence;
        _sampler = sampler;
        _hub = hub;
        _logger = logger;
    }

    public MetricsFrameDto? LatestFrame { get; private set; }

    /// <summary>Builds a frame covering the time since the previous call.</summary>
    public MetricsFrameDto BuildFrame()
    {
        long now = Stopwatch.GetTimestamp();
        double seconds = _lastTimestamp == 0
            ? 1.0
            : Math.Max(0.001, Stopwatch.GetElapsedTime(_lastTimestamp, now).TotalSeconds);

        long written = _channel.TotalWritten;
        long processed = _metrics.ProcessedTotal;
        var latency = LatencyStats.FromSamples(_metrics.TakeWindow());
        var sim = _simulation.GetStatus();

        var frame = new MetricsFrameDto
        {
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            IngestPerSecond = Math.Round((written - _lastWritten) / seconds, 1),
            ProcessedPerSecond = Math.Round((processed - _lastProcessed) / seconds, 1),
            LatencyP50Ms = Math.Round(latency.P50Ms, 3),
            LatencyP95Ms = Math.Round(latency.P95Ms, 3),
            LatencyP99Ms = Math.Round(latency.P99Ms, 3),
            LatencyMaxMs = Math.Round(latency.MaxMs, 3),
            ChannelDepth = _channel.ApproximateCount,
            DroppedTotal = _channel.TotalDropped,
            ConnectedClients = _connections.Count,
            SimulationRunning = sim.IsRunning,
            SimulationStopReason = sim.StopReason,
            Db = _persistence.State,
            PersistedRowsTotal = _persistence.RowsWritten,
            PersistSampleEvery = _sampler.SampleEvery,
        };

        _lastWritten = written;
        _lastProcessed = processed;
        _lastTimestamp = now;
        LatestFrame = frame;
        return frame;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        TryBuildFrame(); // establish the baseline
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                // A metrics failure must never take the host down.
                var frame = TryBuildFrame();
                if (frame is null || _connections.Count == 0) continue;

                try
                {
                    await _hub.Clients.Group(TelemetryHub.DashboardGroup)
                        .SendAsync(MetricsMethod, frame, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Failed to broadcast metrics frame.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // shutdown
        }
    }

    private MetricsFrameDto? TryBuildFrame()
    {
        try
        {
            return BuildFrame();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to build metrics frame.");
            return null;
        }
    }
}
