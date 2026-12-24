using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using NSubstitute;
using TelemetryPlatform.Application.DTOs;
using TelemetryPlatform.Domain.Enums;
using TelemetryPlatform.Infrastructure.SignalR;
using Xunit;

namespace TelemetryPlatform.Infrastructure.Tests;

public sealed class HubContextAlertBroadcasterTests
{
    [Fact]
    public async Task Sends_ReceiveAlert_to_the_dashboard_group()
    {
        var hub = HubMocks.Create(out var proxy, out var clients);
        var broadcaster = new HubContextAlertBroadcaster(hub);
        var alert = new AlertFrameDto { SensorId = 2, Value = 3710.9, Severity = AlertSeverity.Critical, Reason = "test" };

        await broadcaster.BroadcastAlertAsync(alert);

        clients.Received(1).Group(TelemetryHub.DashboardGroup);
        await proxy.Received(1).SendCoreAsync(
            "ReceiveAlert",
            Arg.Is<object?[]>(args => args.Length == 1 && ReferenceEquals(args[0], alert)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Passes_the_cancellation_token_through()
    {
        var hub = HubMocks.Create(out var proxy, out _);
        using var cts = new CancellationTokenSource();

        await new HubContextAlertBroadcaster(hub).BroadcastAlertAsync(new AlertFrameDto(), cts.Token);

        await proxy.Received(1).SendCoreAsync("ReceiveAlert", Arg.Any<object?[]>(), cts.Token);
    }
}

public sealed class ConnectionTrackerTests
{
    [Fact]
    public void Counts_up_and_down_and_never_below_zero()
    {
        var tracker = new ConnectionTracker();
        tracker.Connected();
        tracker.Connected();
        tracker.Disconnected();
        tracker.Count.Should().Be(1);

        tracker.Disconnected();
        tracker.Disconnected();
        tracker.Count.Should().Be(0);
    }
}
