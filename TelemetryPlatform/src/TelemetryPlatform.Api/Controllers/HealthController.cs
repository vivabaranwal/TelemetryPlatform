using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TelemetryPlatform.Infrastructure.Channels;
using TelemetryPlatform.Infrastructure.Persistence;
using TelemetryPlatform.Infrastructure.SignalR;
using TelemetryPlatform.Infrastructure.Simulation;

namespace TelemetryPlatform.Api.Controllers;

/// <summary>
/// Liveness and diagnostics. Used by Render's health check and the dashboard's
/// "waking up" poll. Never touches the database (so it does not keep a free
/// Neon database awake) and never returns secrets.
/// </summary>
[ApiController]
[Route("[controller]")]
[DisableRateLimiting]
public sealed class HealthController : ControllerBase
{
    private static readonly DateTimeOffset StartedAt = DateTimeOffset.UtcNow;

    private readonly TelemetryChannelSingleton _channel;
    private readonly PersistenceStatus _persistence;
    private readonly ISimulationService _simulation;
    private readonly ConnectionTracker _connections;

    public HealthController(
        TelemetryChannelSingleton channel,
        PersistenceStatus persistence,
        ISimulationService simulation,
        ConnectionTracker connections)
    {
        _channel = channel;
        _persistence = persistence;
        _simulation = simulation;
        _connections = connections;
    }

    /// <summary>Always 200 while the process is up. "db" says whether data is being stored.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(HealthResponse), StatusCodes.Status200OK)]
    public IActionResult Get()
    {
        var response = new HealthResponse
        {
            Status = "Healthy",
            Version = typeof(HealthController).Assembly.GetName().Version?.ToString() ?? "0.0.0",
            UtcNow = DateTimeOffset.UtcNow,
            UptimeSeconds = (long)(DateTimeOffset.UtcNow - StartedAt).TotalSeconds,
            Db = _persistence.State,
            Message = _persistence.State switch
            {
                PersistenceStatus.NotConfigured => "No database configured: live charts and alerts work, nothing is stored.",
                PersistenceStatus.Error => "Database is configured but not reachable right now: live data still works, storing is retried.",
                _ => null,
            },
            SimulationRunning = _simulation.IsRunning,
            ConnectedClients = _connections.Count,
            ChannelDepth = _channel.ApproximateCount,
            TotalPacketsReceived = _channel.TotalWritten,
            TotalPacketsDropped = _channel.TotalDropped,
            PersistedRows = _persistence.RowsWritten,
        };

        return Ok(response);
    }
}

/// <summary>Response body for the health endpoint.</summary>
public sealed class HealthResponse
{
    public string Status { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public DateTimeOffset UtcNow { get; init; }
    public long UptimeSeconds { get; init; }

    /// <summary>"not configured", "connecting", "ok" or "error".</summary>
    public string Db { get; init; } = string.Empty;
    public string? Message { get; init; }
    public bool SimulationRunning { get; init; }
    public int ConnectedClients { get; init; }
    public int ChannelDepth { get; init; }
    public long TotalPacketsReceived { get; init; }
    public long TotalPacketsDropped { get; init; }
    public long PersistedRows { get; init; }
}
