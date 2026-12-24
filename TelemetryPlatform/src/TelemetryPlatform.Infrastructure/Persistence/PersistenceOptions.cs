namespace TelemetryPlatform.Infrastructure.Persistence;

/// <summary>
/// Settings that keep the free PostgreSQL database (Neon, 0.5 GB) small.
/// Bound from the "Persistence" section, e.g. env var Persistence__SampleEvery=10.
/// </summary>
public sealed class PersistenceOptions
{
    public const string SectionName = "Persistence";

    /// <summary>
    /// Persist one point in N. Anomaly detection still runs on every point.
    /// At 1 000 points/s and N=10 this writes 100 rows/s. Values below 1 are treated as 1.
    /// </summary>
    public int SampleEvery { get; set; } = 10;

    /// <summary>Rows older than this are deleted by the retention job.</summary>
    public double RetentionHours { get; set; } = 6;

    /// <summary>How often the retention job runs.</summary>
    public double CleanupIntervalMinutes { get; set; } = 10;

    /// <summary>Maximum rows per binary COPY.</summary>
    public int MaxBatchSize { get; set; } = 5_000;

    /// <summary>How often a partial batch is flushed.</summary>
    public int FlushIntervalMilliseconds { get; set; } = 1_000;

    /// <summary>Points buffered for the writer before the oldest are dropped (e.g. while the DB is down).</summary>
    public int BufferCapacity { get; set; } = 50_000;
}
