using TelemetryPlatform.Domain.ValueObjects;

namespace TelemetryPlatform.Infrastructure.Persistence;

/// <summary>Where sampled points go to be stored. Must never block the caller.</summary>
public interface ITelemetrySink
{
    void Enqueue(TelemetryPoint point);
}

/// <summary>Used when no database is configured: points are not stored.</summary>
public sealed class NullTelemetrySink : ITelemetrySink
{
    public void Enqueue(TelemetryPoint point) { }
}
