using System.Diagnostics;

namespace TelemetryPlatform.Application.Metrics;

/// <summary>
/// Collects per-point latency (enqueue to broadcast dispatch) and processed counts.
///
/// Written by the single processing worker; read once per second by the metrics
/// broadcaster (or the load test), which swaps out the current window.
/// A short lock per sample is cheap at these rates (uncontended, ~tens of ns).
/// </summary>
public sealed class PipelineMetrics
{
    /// <summary>Samples kept per window. Extra samples in the same window are counted but not stored.</summary>
    public const int MaxSamplesPerWindow = 1 << 17; // 131 072

    private readonly object _lock = new();
    private double[] _samples = new double[1024];
    private int _count;
    private long _processedTotal;

    /// <summary>Total points processed by the worker since startup.</summary>
    public long ProcessedTotal => Interlocked.Read(ref _processedTotal);

    /// <summary>Records one processed point that was enqueued at <paramref name="enqueuedTimestamp"/>.</summary>
    public void RecordProcessed(long enqueuedTimestamp)
    {
        Interlocked.Increment(ref _processedTotal);
        if (enqueuedTimestamp == 0) return;

        double ms = Stopwatch.GetElapsedTime(enqueuedTimestamp).TotalMilliseconds;
        RecordLatencyMs(ms);
    }

    /// <summary>Records a raw latency sample in milliseconds.</summary>
    public void RecordLatencyMs(double ms)
    {
        lock (_lock)
        {
            if (_count == _samples.Length)
            {
                if (_samples.Length >= MaxSamplesPerWindow) return;
                Array.Resize(ref _samples, Math.Min(_samples.Length * 2, MaxSamplesPerWindow));
            }
            _samples[_count++] = ms;
        }
    }

    /// <summary>
    /// Returns the latency samples recorded since the previous call and starts a new window.
    /// </summary>
    public double[] TakeWindow()
    {
        lock (_lock)
        {
            var result = new double[_count];
            Array.Copy(_samples, result, _count);
            _count = 0;
            return result;
        }
    }
}
