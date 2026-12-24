using Microsoft.Extensions.Options;

namespace TelemetryPlatform.Infrastructure.Persistence;

/// <summary>
/// Keeps exactly one point in every N, counted per sensor, so every sensor is sampled
/// evenly even though the sensors' points arrive interleaved in the channel.
/// Deterministic, so the stored rate is predictable. Thread-safe.
/// </summary>
public class PerSensorSampler
{
    private readonly int _every;
    private readonly long[] _counters = new long[short.MaxValue + 1];

    public PerSensorSampler(int every)
    {
        _every = Math.Max(1, every);
    }

    /// <summary>One point in this many is kept.</summary>
    public int Every => _every;

    /// <summary>True for a sensor's 1st, (N+1)th, (2N+1)th ... point.</summary>
    public bool ShouldTake(short sensorId)
    {
        if (_every == 1) return true;
        long n = Interlocked.Increment(ref _counters[sensorId & 0x7FFF]);
        return (n - 1) % _every == 0;
    }
}

/// <summary>Decides which points are persisted (Persistence:SampleEvery).</summary>
public sealed class PersistenceSampler : PerSensorSampler
{
    public PersistenceSampler(IOptions<PersistenceOptions> options)
        : base(options.Value.SampleEvery) { }

    public PersistenceSampler(int sampleEvery) : base(sampleEvery) { }

    /// <summary>One point in this many is persisted.</summary>
    public int SampleEvery => Every;

    public bool ShouldPersist(short sensorId) => ShouldTake(sensorId);
}
