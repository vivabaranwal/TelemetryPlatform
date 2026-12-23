using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TelemetryPlatform.Infrastructure.Persistence;
using Xunit;

namespace TelemetryPlatform.Infrastructure.Tests;

public sealed class PersistenceSamplerTests
{
    [Theory]
    [InlineData(10, 1000, 100)]
    [InlineData(1, 250, 250)]
    [InlineData(3, 10, 4)]   // points 1, 4, 7, 10
    [InlineData(0, 50, 50)]  // < 1 is treated as 1
    [InlineData(-5, 50, 50)]
    public void Keeps_one_point_in_N(int every, int points, int expected)
    {
        var sampler = new PersistenceSampler(every);
        int kept = Enumerable.Range(0, points).Count(_ => sampler.ShouldPersist(sensorId: 1));
        kept.Should().Be(expected);
    }

    [Fact]
    public void Samples_each_sensor_evenly_when_points_are_interleaved()
    {
        var sampler = new PersistenceSampler(10);
        var keptPerSensor = new int[10];

        // 10 sensors writing round-robin, 100 points each
        for (int i = 0; i < 1000; i++)
        {
            short sensor = (short)(i % 10);
            if (sampler.ShouldPersist(sensor)) keptPerSensor[sensor]++;
        }

        keptPerSensor.Should().OnlyContain(n => n == 10,
            "a global counter would keep only one sensor; per-sensor counting keeps 1 in 10 of each");
    }

    [Fact]
    public void Default_options_sample_every_tenth_point()
    {
        new PersistenceSampler(Options.Create(new PersistenceOptions())).SampleEvery.Should().Be(10);
    }
}

public sealed class RetentionCleanupServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Cutoff_is_now_minus_retention()
    {
        long cutoff = RetentionCleanupService.ComputeCutoffUnixMs(Now, TimeSpan.FromHours(6));
        cutoff.Should().Be(new DateTimeOffset(2026, 1, 1, 6, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds());
    }

    [Fact]
    public async Task RunOnce_deletes_rows_older_than_RetentionHours()
    {
        var repo = new FakeTelemetryRepository { RowsToReportDeleted = 42 };
        var status = new PersistenceStatus(true);
        var service = new RetentionCleanupService(
            repo, status,
            Options.Create(new PersistenceOptions { RetentionHours = 6, CleanupIntervalMinutes = 10 }),
            new FixedTimeProvider(Now),
            NullLogger<RetentionCleanupService>.Instance);

        int deleted = await service.RunOnceAsync(CancellationToken.None);

        deleted.Should().Be(42);
        repo.DeleteCutoffs.Should().ContainSingle()
            .Which.Should().Be(Now.AddHours(-6).ToUnixTimeMilliseconds());
        status.RowsDeleted.Should().Be(42);
    }

    [Fact]
    public void Defaults_are_six_hours_every_ten_minutes()
    {
        var service = new RetentionCleanupService(
            new FakeTelemetryRepository(), new PersistenceStatus(true),
            Options.Create(new PersistenceOptions()), TimeProvider.System,
            NullLogger<RetentionCleanupService>.Instance);

        service.Retention.Should().Be(TimeSpan.FromHours(6));
        service.Interval.Should().Be(TimeSpan.FromMinutes(10));
    }

    [Fact]
    public async Task Runs_immediately_on_start()
    {
        var repo = new FakeTelemetryRepository();
        var service = new RetentionCleanupService(
            repo, new PersistenceStatus(true),
            Options.Create(new PersistenceOptions()), TimeProvider.System,
            NullLogger<RetentionCleanupService>.Instance);

        await service.StartAsync(CancellationToken.None);
        await Wait.UntilAsync(() => !repo.DeleteCutoffs.IsEmpty);
        await service.StopAsync(CancellationToken.None);

        repo.DeleteCutoffs.Should().NotBeEmpty();
    }
}
