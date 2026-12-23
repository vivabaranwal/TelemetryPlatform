namespace TelemetryPlatform.Infrastructure.Persistence;

/// <summary>
/// Shared, thread-safe view of the database state for /health and the metrics HUD.
/// Never holds connection details or raw exception text.
/// </summary>
public sealed class PersistenceStatus
{
    public const string NotConfigured = "not configured";
    public const string Connecting = "connecting";
    public const string Ok = "ok";
    public const string Error = "error";

    private volatile string _state;
    private long _rowsWritten;
    private long _rowsDeleted;

    public PersistenceStatus(bool configured)
    {
        IsConfigured = configured;
        _state = configured ? Connecting : NotConfigured;
    }

    public bool IsConfigured { get; }

    /// <summary>"not configured", "connecting", "ok" or "error".</summary>
    public string State => _state;

    public long RowsWritten => Interlocked.Read(ref _rowsWritten);

    public long RowsDeleted => Interlocked.Read(ref _rowsDeleted);

    public DateTimeOffset? LastSuccessUtc { get; private set; }

    public void MarkWritten(int rows)
    {
        if (!IsConfigured) return;
        Interlocked.Add(ref _rowsWritten, rows);
        LastSuccessUtc = DateTimeOffset.UtcNow;
        _state = Ok;
    }

    public void MarkDeleted(int rows)
    {
        if (!IsConfigured) return;
        Interlocked.Add(ref _rowsDeleted, rows);
    }

    public void MarkHealthy()
    {
        if (!IsConfigured) return;
        LastSuccessUtc = DateTimeOffset.UtcNow;
        _state = Ok;
    }

    public void MarkError()
    {
        if (!IsConfigured) return;
        _state = Error;
    }
}
