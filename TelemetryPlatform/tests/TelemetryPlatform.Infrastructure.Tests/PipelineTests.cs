using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using TelemetryPlatform.Application.Interfaces;
using TelemetryPlatform.Application.Metrics;
using TelemetryPlatform.Application.Services;
using TelemetryPlatform.Domain.Interfaces;
using TelemetryPlatform.Domain.ValueObjects;
using TelemetryPlatform.Infrastructure.BackgroundServices;
using TelemetryPlatform.Infrastructure.Channels;
using TelemetryPlatform.Infrastructure.Persistence;
using Xunit;

namespace TelemetryPlatform.Infrastructure.Tests;

public sealed class TelemetryChannelSingletonTests
{
    [Fact]
    public void Counts_points_dropped_by_DropOldest()
    {
        var channel = new TelemetryChannelSingleton(Options.Create(new TelemetryChannelOptions { Capacity = 4 }));

        for (int i = 0; i < 10; i++) channel.TryWrite(new TelemetryPoint(i, 1, i));

        channel.TotalWritten.Should().Be(10);
        channel.TotalDropped.Should().Be(6);
        channel.ApproximateCount.Should().Be(4);

        channel.TryRead(out var first, out long enqueuedAt).Should().BeTrue();
        first.Timestamp.Should().Be(6, "the oldest points were dropped");
        enqueuedAt.Should().BeGreaterThan(0);
    }
}

public sealed class TelemetryProcessingWorkerTests
{
    private sealed class CountingDetector : IAnomalyDetector
    {
        public int Calls;
        public AnomalyResult? Analyse(in TelemetryPoint point)
        {
            Interlocked.Increment(ref Calls);
            return null;
        }
    }

    [Fact]
    public async Task Detects_on_every_point_but_persists_and_broadcasts_one_in_N()
    {
        var channel = new TelemetryChannelSingleton(Options.Create(new TelemetryChannelOptions { Capacity = 4096 }));
        var detector = new CountingDetector();
        var processing = new TelemetryProcessingService(
            detector, Substitute.For<IAlertBroadcaster>(),
            Options.Create(new AnomalyDetectionOptions()),
            NullLogger<TelemetryProcessingService>.Instance);
        var hub = HubMocks.Create(out var proxy, out _);
        var sink = new CountingSink();
        var metrics = new PipelineMetrics();

        var worker = new TelemetryProcessingWorker(
            channel, processing, hub, channel, sink,
            new PersistenceSampler(10), metrics,
            Options.Create(new WorkerOptions { BroadcastSampleRate = 10, MetricsLogIntervalSeconds = 3600 }),
            NullLogger<TelemetryProcessingWorker>.Instance);

        // 10 sensors × 100 points, interleaved like the simulation
        for (int i = 0; i < 1000; i++) channel.TryWrite(new TelemetryPoint(i, (short)(i % 10), 2000 + i % 7));

        await worker.StartAsync(CancellationToken.None);
        await Wait.UntilAsync(() => metrics.ProcessedTotal == 1000);
        await worker.StopAsync(CancellationToken.None);

        detector.Calls.Should().Be(1000, "anomaly detection runs on every point");
        sink.Count.Should().Be(100, "Persistence:SampleEvery = 10");
        await proxy.Received(100).SendCoreAsync("ReceiveTelemetry", Arg.Any<object?[]>(), Arg.Any<CancellationToken>());

        var latency = LatencyStats.FromSamples(metrics.TakeWindow());
        latency.Count.Should().Be(1000);
        latency.P50Ms.Should().BeGreaterThanOrEqualTo(0);
    }
}
