namespace TelemetryPlatform.Infrastructure.Simulation;

/// <summary>Control surface of the in-process simulation (used by the REST controller).</summary>
public interface ISimulationService
{
    bool IsRunning { get; }

    SimulationStatus GetStatus();

    /// <summary>Starts a run. Returns false if one is already running.</summary>
    bool Start();

    /// <summary>Stops the run. Returns false if none is running.</summary>
    Task<bool> StopAsync();
}
