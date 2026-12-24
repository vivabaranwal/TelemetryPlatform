namespace TelemetryPlatform.Infrastructure.SignalR;

/// <summary>
/// Controls whether clients may push telemetry into the hub ("Ingestion" section).
/// Off by default: on a public URL any visitor could otherwise inject data.
/// Turn on (Ingestion__AllowHubIngest=true) only for local testing with tools/SensorSimulator.
/// </summary>
public sealed class HubIngestionOptions
{
    public const string SectionName = "Ingestion";

    public bool AllowHubIngest { get; set; }

    /// <summary>Per-connection cap on SendTelemetry calls per second.</summary>
    public int MaxPacketsPerSecondPerConnection { get; set; } = 2_000;

    /// <summary>Accepted sensor ids are 0..MaxSensorId.</summary>
    public short MaxSensorId { get; set; } = 1023;
}
