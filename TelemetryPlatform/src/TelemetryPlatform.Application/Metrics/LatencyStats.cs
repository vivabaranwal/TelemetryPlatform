namespace TelemetryPlatform.Application.Metrics;

/// <summary>Summary of a set of latency samples, in milliseconds.</summary>
public readonly record struct LatencyStats(int Count, double P50Ms, double P95Ms, double P99Ms, double MaxMs)
{
    public static readonly LatencyStats Empty = new(0, 0, 0, 0, 0);

    /// <summary>
    /// Computes nearest-rank percentiles. Sorts <paramref name="samples"/> in place.
    /// </summary>
    public static LatencyStats FromSamples(double[] samples, int count)
    {
        if (count <= 0) return Empty;

        Array.Sort(samples, 0, count);
        return new LatencyStats(
            count,
            Percentile(samples, count, 0.50),
            Percentile(samples, count, 0.95),
            Percentile(samples, count, 0.99),
            samples[count - 1]);
    }

    public static LatencyStats FromSamples(double[] samples) => FromSamples(samples, samples.Length);

    private static double Percentile(double[] sorted, int count, double p)
    {
        // Nearest-rank method: the smallest value with at least p of samples at or below it.
        int rank = (int)Math.Ceiling(p * count);
        int index = Math.Clamp(rank - 1, 0, count - 1);
        return sorted[index];
    }
}
