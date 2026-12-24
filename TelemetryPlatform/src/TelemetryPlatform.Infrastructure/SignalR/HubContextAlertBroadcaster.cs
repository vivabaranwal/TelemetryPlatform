using Microsoft.AspNetCore.SignalR;
using TelemetryPlatform.Application.DTOs;
using TelemetryPlatform.Application.Interfaces;

namespace TelemetryPlatform.Infrastructure.SignalR;

/// <summary>
/// Implements <see cref="IAlertBroadcaster"/> with <see cref="IHubContext{TelemetryHub}"/>,
/// so the Application layer can push alerts without referencing SignalR.
/// Registered as a singleton; IHubContext is thread-safe.
/// </summary>
public sealed class HubContextAlertBroadcaster : IAlertBroadcaster
{
    public const string AlertMethod = "ReceiveAlert";

    private readonly IHubContext<TelemetryHub> _hubContext;

    public HubContextAlertBroadcaster(IHubContext<TelemetryHub> hubContext)
    {
        _hubContext = hubContext;
    }

    public Task BroadcastAlertAsync(AlertFrameDto alert, CancellationToken cancellationToken = default) =>
        _hubContext.Clients
            .Group(TelemetryHub.DashboardGroup)
            .SendAsync(AlertMethod, alert, cancellationToken);
}
