using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using NSubstitute;
using TelemetryPlatform.Domain.Entities;
using TelemetryPlatform.Domain.Interfaces;
using TelemetryPlatform.Domain.ValueObjects;
using TelemetryPlatform.Infrastructure.Persistence;
using TelemetryPlatform.Infrastructure.SignalR;

namespace TelemetryPlatform.Infrastructure.Tests;

/// <summary>In-memory repository that records every batch it is given.</summary>
internal sealed class FakeTelemetryRepository : ITelemetryRepository
{
    private readonly ConcurrentQueue<int> _batchSizes = new();
    private long _rows;

    public int EnsureSchemaCalls;
    public bool FailInserts;
    public bool FailSchema;
    public readonly ConcurrentQueue<long> DeleteCutoffs = new();
    public int RowsToReportDeleted;

    public IReadOnlyList<int> BatchSizes => _batchSizes.ToArray();
    public long TotalRows => Interlocked.Read(ref _rows);

    public Task EnsureSchemaAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref EnsureSchemaCalls);
        if (FailSchema) throw new InvalidOperationException("schema failed");
        return Task.CompletedTask;
    }

    public Task<int> BulkInsertAsync(IReadOnlyList<SensorReading> readings, CancellationToken cancellationToken)
    {
        if (FailInserts) throw new TelemetryPersistenceException("insert failed");
        _batchSizes.Enqueue(readings.Count);
        Interlocked.Add(ref _rows, readings.Count);
        return Task.FromResult(readings.Count);
    }

    public Task<long> GetTotalCountAsync(CancellationToken cancellationToken) => Task.FromResult(TotalRows);

    public Task<int> DeleteOlderThanAsync(long cutoffUnixMs, CancellationToken cancellationToken)
    {
        DeleteCutoffs.Enqueue(cutoffUnixMs);
        return Task.FromResult(RowsToReportDeleted);
    }
}

internal sealed class CountingSink : ITelemetrySink
{
    private int _count;
    public int Count => Volatile.Read(ref _count);
    public void Enqueue(TelemetryPoint point) => Interlocked.Increment(ref _count);
}

internal sealed class FixedTimeProvider : TimeProvider
{
    private DateTimeOffset _now;
    public FixedTimeProvider(DateTimeOffset now) => _now = now;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

internal static class HubMocks
{
    /// <summary>IHubContext whose Clients.Group(...) returns <paramref name="proxy"/>.</summary>
    public static IHubContext<TelemetryHub> Create(out IClientProxy proxy, out IHubClients clients)
    {
        var hub = Substitute.For<IHubContext<TelemetryHub>>();
        clients = Substitute.For<IHubClients>();
        proxy = Substitute.For<IClientProxy>();
        hub.Clients.Returns(clients);
        clients.Group(Arg.Any<string>()).Returns(proxy);
        return hub;
    }
}

internal static class Wait
{
    public static async Task UntilAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) return;
            await Task.Delay(10);
        }
    }
}
