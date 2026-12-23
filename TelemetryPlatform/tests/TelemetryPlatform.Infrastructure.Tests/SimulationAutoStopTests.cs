using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TelemetryPlatform.Infrastructure.Channels;
using TelemetryPlatform.Infrastructure.SignalR;
using TelemetryPlatform.Infrastructure.Simulation;
using Xunit;

namespace TelemetryPlatform.Infrastructure.Tests;

public sealed class SimulationGuardTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Stops_after_max_duration_even_with_viewers()
    {
        var guard = new SimulationGuard(T0, TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(2));

        guard.Evaluate(T0.AddMinutes(14.9), connectedClients: 3).Should().BeNull();
        guard.Evaluate(T0.AddMinutes(15), connectedClients: 3).Should().Be(SimulationGuard.MaxDurationReason);
    }

    [Fact]
    public void Stops_after_two_minutes_without_a_dashboard()
    {
        var guard = new SimulationGuard(T0, TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(2));

        guard.Evaluate(T0.AddMinutes(1), connectedClients: 0).Should().BeNull();
        guard.Evaluate(T0.AddMinutes(2), connectedClients: 0).Should().Be(SimulationGuard.NoDashboardReason);
    }

    [Fact]
    public void A_viewer_resets_the_idle_clock()
    {
        var guard = new SimulationGuard(T0, TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(2));

        guard.Evaluate(T0.AddMinutes(1.5), connectedClients: 1).Should().BeNull();  // seen at 1.5
        guard.Evaluate(T0.AddMinutes(3.0), connectedClients: 0).Should().BeNull();  // 1.5 min idle
        guard.Evaluate(T0.AddMinutes(3.5), connectedClients: 0).Should().Be(SimulationGuard.NoDashboardReason);
    }
}

public sealed class SimulationServiceAutoStopTests
{
    private static SimulationService Create(ConnectionTracker tracker, SimulationOptions options) =>
        new(new TelemetryChannelSingleton(Options.Create(new TelemetryChannelOptions { Capacity = 1024 })),
            tracker,
            Options.Create(options),
            TimeProvider.System,
            NullLogger<SimulationService>.Instance);

    [Fact]
    public async Task Run_stops_by_itself_after_MaxMinutes()
    {
        var tracker = new ConnectionTracker();
        tracker.Connected();
        var sim = Create(tracker, new SimulationOptions
        {
            MaxMinutes = 0.3 / 60,          // 0.3 s
            IdleStopMinutes = 10,
            WatchdogIntervalSeconds = 0.05,
            SensorCount = 2,
            Hz = 50,
        });

        sim.Start().Should().BeTrue();
        sim.IsRunning.Should().BeTrue();

        await Wait.UntilAsync(() => !sim.IsRunning, TimeSpan.FromSeconds(5));

        sim.IsRunning.Should().BeFalse();
        sim.GetStatus().StopReason.Should().Be(SimulationGuard.MaxDurationReason);
        sim.GetStatus().PacketsSent.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Run_stops_when_no_dashboard_is_connected()
    {
        var sim = Create(new ConnectionTracker(), new SimulationOptions
        {
            MaxMinutes = 10,
            IdleStopMinutes = 0.3 / 60,     // 0.3 s
            WatchdogIntervalSeconds = 0.05,
            SensorCount = 1,
            Hz = 10,
        });

        sim.Start().Should().BeTrue();
        await Wait.UntilAsync(() => !sim.IsRunning, TimeSpan.FromSeconds(5));

        sim.IsRunning.Should().BeFalse();
        sim.GetStatus().StopReason.Should().Be(SimulationGuard.NoDashboardReason);
    }

    [Fact]
    public async Task Run_keeps_going_while_a_dashboard_is_connected_and_can_be_stopped_and_restarted()
    {
        var tracker = new ConnectionTracker();
        tracker.Connected();
        var sim = Create(tracker, new SimulationOptions
        {
            MaxMinutes = 10,
            IdleStopMinutes = 0.2 / 60,
            WatchdogIntervalSeconds = 0.05,
            SensorCount = 1,
            Hz = 10,
        });

        sim.Start().Should().BeTrue();
        await Task.Delay(600);
        sim.IsRunning.Should().BeTrue("a dashboard is connected");

        (await sim.StopAsync()).Should().BeTrue();
        await Wait.UntilAsync(() => !sim.IsRunning);
        sim.GetStatus().StopReason.Should().Be("stopped");

        sim.Start().Should().BeTrue("a stopped simulation can start again");
        sim.GetStatus().StopReason.Should().BeNull();
        await sim.StopAsync();
    }

    [Fact]
    public void Second_start_while_running_is_refused()
    {
        var tracker = new ConnectionTracker();
        tracker.Connected();
        var sim = Create(tracker, new SimulationOptions { SensorCount = 1, Hz = 10 });

        sim.Start().Should().BeTrue();
        sim.Start().Should().BeFalse();
        sim.StopAsync().GetAwaiter().GetResult();
    }
}
