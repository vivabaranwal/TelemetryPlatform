namespace TelemetryPlatform.Infrastructure.Simulation;

/// <summary>
/// Settings for the in-process simulation ("Simulation" section, e.g. Simulation__MaxMinutes=15).
/// </summary>
public sealed class SimulationOptions
{
    public const string SectionName = "Simulation";

    /// <summary>A run stops by itself after this many minutes.</summary>
    public double MaxMinutes { get; set; } = 15;

    /// <summary>A run stops after this many minutes with no dashboard connected.</summary>
    public double IdleStopMinutes { get; set; } = 2;

    /// <summary>How often the auto-stop rules are checked.</summary>
    public double WatchdogIntervalSeconds { get; set; } = 5;

    /// <summary>Number of simulated sensors. 10 sensors × 100 Hz = 1 000 packets/s.</summary>
    public int SensorCount { get; set; } = 10;

    /// <summary>Packets per second per sensor.</summary>
    public int Hz { get; set; } = 100;

    /// <summary>Chance per packet of an injected spike (anomaly).</summary>
    public double SpikeProbability { get; set; } = 0.003;
}
