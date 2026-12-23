using FluentAssertions;
using TelemetryPlatform.Application.Metrics;
using Xunit;

namespace TelemetryPlatform.Application.Tests;

public sealed class LatencyStatsTests
{
    [Fact]
    public void Nearest_rank_percentiles_of_1_to_100()
    {
        var samples = Enumerable.Range(1, 100).Select(i => (double)i).Reverse().ToArray();

        var s = LatencyStats.FromSamples(samples);

        s.Count.Should().Be(100);
        s.P50Ms.Should().Be(50);
        s.P95Ms.Should().Be(95);
        s.P99Ms.Should().Be(99);
        s.MaxMs.Should().Be(100);
    }

    [Fact]
    public void Empty_input_gives_zeroes()
    {
        LatencyStats.FromSamples(Array.Empty<double>()).Should().Be(LatencyStats.Empty);
    }

    [Fact]
    public void Single_sample_is_every_percentile()
    {
        var s = LatencyStats.FromSamples(new[] { 0.42 });
        s.P50Ms.Should().Be(0.42);
        s.P99Ms.Should().Be(0.42);
    }
}

public sealed class PipelineMetricsTests
{
    [Fact]
    public void TakeWindow_returns_samples_and_starts_a_new_window()
    {
        var m = new PipelineMetrics();
        m.RecordLatencyMs(1);
        m.RecordLatencyMs(2);

        m.TakeWindow().Should().Equal(1, 2);
        m.TakeWindow().Should().BeEmpty();
    }

    [Fact]
    public void RecordProcessed_counts_and_measures_from_the_enqueue_timestamp()
    {
        var m = new PipelineMetrics();
        long enqueued = System.Diagnostics.Stopwatch.GetTimestamp();

        m.RecordProcessed(enqueued);

        m.ProcessedTotal.Should().Be(1);
        m.TakeWindow().Should().ContainSingle().Which.Should().BeGreaterThanOrEqualTo(0);
    }
}
