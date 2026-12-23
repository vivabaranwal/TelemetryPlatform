namespace TelemetryPlatform.Infrastructure.Simulation;

/// <summary>
/// Pure auto-stop rules for a simulation run, kept separate so they are easy to test.
/// </summary>
public sealed class SimulationGuard
{
    public const string MaxDurationReason = "max-duration";
    public const string NoDashboardReason = "no-dashboard";

    private readonly TimeSpan _maxDuration;
    private readonly TimeSpan _idleStop;
    private readonly DateTimeOffset _startedAt;
    private DateTimeOffset _lastClientSeenAt;

    public SimulationGuard(DateTimeOffset startedAt, TimeSpan maxDuration, TimeSpan idleStop)
    {
        _startedAt = startedAt;
        _lastClientSeenAt = startedAt;
        _maxDuration = maxDuration;
        _idleStop = idleStop;
    }

    /// <summary>
    /// Returns a stop reason, or null if the run may continue.
    /// Call periodically with the current time and the number of connected dashboards.
    /// </summary>
    public string? Evaluate(DateTimeOffset now, int connectedClients)
    {
        if (connectedClients > 0)
            _lastClientSeenAt = now;

        if (now - _startedAt >= _maxDuration)
            return MaxDurationReason;

        if (connectedClients == 0 && now - _lastClientSeenAt >= _idleStop)
            return NoDashboardReason;

        return null;
    }
}
