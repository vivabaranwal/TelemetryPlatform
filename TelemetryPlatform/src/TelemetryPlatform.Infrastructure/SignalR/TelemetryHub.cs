using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TelemetryPlatform.Application.DTOs;
using TelemetryPlatform.Domain.Interfaces;
using TelemetryPlatform.Domain.ValueObjects;

namespace TelemetryPlatform.Infrastructure.SignalR;

/// <summary>
/// SignalR hub for real-time telemetry.
///
/// OUTBOUND (server → dashboard): the worker and broadcasters push "ReceiveTelemetry",
/// "ReceiveAlert" and "ReceiveMetrics" through IHubContext. The hub itself exposes no
/// broadcast methods, so a client cannot fake alerts for other viewers.
///
/// INBOUND (simulator → server): <see cref="SendTelemetry"/> is disabled unless
/// Ingestion:AllowHubIngest is true. When enabled, packets are validated and
/// rate limited per connection.
/// </summary>
public sealed class TelemetryHub : Hub
{
    private const string RateWindowKey = "ingest-window";

    private readonly ITelemetryChannel _channel;
    private readonly ConnectionTracker _connections;
    private readonly HubIngestionOptions _ingestion;
    private readonly ILogger<TelemetryHub> _logger;

    // Hub group name for all connected dashboard clients
    public const string DashboardGroup = "dashboard";

    public TelemetryHub(
        ITelemetryChannel channel,
        ConnectionTracker connections,
        IOptions<HubIngestionOptions> ingestion,
        ILogger<TelemetryHub> logger)
    {
        _channel = channel;
        _connections = connections;
        _ingestion = ingestion.Value;
        _logger = logger;
    }

    /// <summary>
    /// Ingest one packet from an external simulator. Synchronous and non-blocking:
    /// the packet is queued or dropped (channel full).
    /// </summary>
    public void SendTelemetry(TelemetryPacketDto packet)
    {
        if (!_ingestion.AllowHubIngest)
            throw new HubException("Telemetry ingestion over the hub is disabled on this server.");

        if (packet is null)
            throw new HubException("Packet is required.");

        if (packet.SensorId < 0 || packet.SensorId > _ingestion.MaxSensorId)
            throw new HubException($"SensorId must be between 0 and {_ingestion.MaxSensorId}.");

        if (!double.IsFinite(packet.Value) || Math.Abs(packet.Value) > 1e9)
            throw new HubException("Value must be a finite number with magnitude up to 1e9.");

        if (packet.Label is { Length: > 64 })
            throw new HubException("Label must be at most 64 characters.");

        if (!TryConsumeRate())
            throw new HubException("Too many packets on this connection; slow down.");

        var point = new TelemetryPoint(
            timestamp: packet.Timestamp > 0 ? packet.Timestamp : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            sensorId: packet.SensorId,
            value: packet.Value,
            flags: packet.Flags);

        if (!_channel.TryWrite(point))
        {
            _logger.LogDebug("Channel full — dropped packet from Sensor={SensorId}", packet.SensorId);
        }
    }

    private bool TryConsumeRate()
    {
        long second = Environment.TickCount64 / 1000;
        var items = Context.Items;
        if (items.TryGetValue(RateWindowKey, out var raw) && raw is RateWindow w && w.Second == second)
        {
            if (w.Count >= _ingestion.MaxPacketsPerSecondPerConnection) return false;
            w.Count++;
            return true;
        }

        items[RateWindowKey] = new RateWindow { Second = second, Count = 1 };
        return true;
    }

    private sealed class RateWindow
    {
        public long Second;
        public int Count;
    }

    // ── Connection lifecycle ───────────────────────────────────────────────────

    public override async Task OnConnectedAsync()
    {
        _connections.Connected();
        _logger.LogInformation("Client connected: {ConnectionId} (open: {Count})", Context.ConnectionId, _connections.Count);

        await Groups.AddToGroupAsync(Context.ConnectionId, DashboardGroup);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        _connections.Disconnected();
        if (exception is not null)
        {
            _logger.LogInformation("Client disconnected with error: {ConnectionId} ({Error})",
                Context.ConnectionId, exception.GetType().Name);
        }
        else
        {
            _logger.LogInformation("Client disconnected: {ConnectionId}", Context.ConnectionId);
        }

        await base.OnDisconnectedAsync(exception);
    }
}
