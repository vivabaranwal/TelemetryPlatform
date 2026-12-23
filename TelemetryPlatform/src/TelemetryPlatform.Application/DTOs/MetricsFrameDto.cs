namespace TelemetryPlatform.Application.DTOs;

/// <summary>
/// Pushed to dashboards once per second ("ReceiveMetrics") so the HUD can show
/// how the pipeline is doing right now.
/// </summary>
public sealed class MetricsFrameDto
{
    /// <summary>Unix ms when this frame was built.</summary>
    public long Timestamp { get; init; }

    /// <summary>Packets accepted by the channel in the last window, per second.</summary>
    public double IngestPerSecond { get; init; }

    /// <summary>Packets processed by the worker in the last window, per second.</summary>
    public double ProcessedPerSecond { get; init; }

    /// <summary>Enqueue to broadcast-dispatch latency percentiles for the last window, in ms.</summary>
    public double LatencyP50Ms { get; init; }
    public double LatencyP95Ms { get; init; }
    public double LatencyP99Ms { get; init; }
    public double LatencyMaxMs { get; init; }

    /// <summary>Points currently waiting in the channel.</summary>
    public int ChannelDepth { get; init; }

    /// <summary>Points dropped because the channel was full, since startup.</summary>
    public long DroppedTotal { get; init; }

    /// <summary>Open SignalR connections.</summary>
    public int ConnectedClients { get; init; }

    public bool SimulationRunning { get; init; }

    /// <summary>Why the last simulation run ended (null while running or before the first run).</summary>
    public string? SimulationStopReason { get; init; }

    /// <summary>"not configured", "connecting", "ok" or "error".</summary>
    public string Db { get; init; } = string.Empty;

    /// <summary>Rows written to PostgreSQL since startup.</summary>
    public long PersistedRowsTotal { get; init; }

    /// <summary>One point in this many is persisted.</summary>
    public int PersistSampleEvery { get; init; }
}
