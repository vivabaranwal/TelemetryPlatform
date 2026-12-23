namespace TelemetryPlatform.Infrastructure.SignalR;

/// <summary>Counts open SignalR connections (used for the HUD and simulation auto-stop).</summary>
public sealed class ConnectionTracker
{
    private int _count;

    public int Count => Volatile.Read(ref _count);

    public void Connected() => Interlocked.Increment(ref _count);

    public void Disconnected()
    {
        // Never go below zero even if events arrive out of order.
        int current;
        do
        {
            current = Volatile.Read(ref _count);
            if (current == 0) return;
        } while (Interlocked.CompareExchange(ref _count, current - 1, current) != current);
    }
}
