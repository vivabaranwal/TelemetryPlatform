using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TelemetryPlatform.Domain.ValueObjects;
using TelemetryPlatform.Infrastructure.Persistence;
using Xunit;

namespace TelemetryPlatform.Infrastructure.Tests;

public sealed class BulkCopyWriterTests
{
    private static BulkCopyWriter CreateWriter(FakeTelemetryRepository repo, PersistenceStatus status, int batch, int flushMs) =>
        new(repo, status,
            Options.Create(new PersistenceOptions { MaxBatchSize = batch, FlushIntervalMilliseconds = flushMs }),
            NullLogger<BulkCopyWriter>.Instance);

    private static TelemetryPoint Point(int i) => new(1_700_000_000_000 + i, (short)(i % 3), i);

    [Fact]
    public async Task Writes_full_batches_then_flushes_the_remainder_on_the_timer()
    {
        var repo = new FakeTelemetryRepository();
        var status = new PersistenceStatus(configured: true);
        var writer = CreateWriter(repo, status, batch: 10, flushMs: 200);

        await writer.StartAsync(CancellationToken.None);
        await Wait.UntilAsync(() => repo.EnsureSchemaCalls > 0);

        for (int i = 0; i < 25; i++) writer.Enqueue(Point(i));

        await Wait.UntilAsync(() => repo.TotalRows == 25);
        await writer.StopAsync(CancellationToken.None);

        repo.TotalRows.Should().Be(25);
        repo.BatchSizes.Should().OnlyContain(size => size <= 10, "no batch may exceed MaxBatchSize");
        repo.BatchSizes.Sum().Should().Be(25);
        status.RowsWritten.Should().Be(25);
        status.State.Should().Be(PersistenceStatus.Ok);
    }

    [Fact]
    public async Task Flushes_a_partial_batch_on_shutdown()
    {
        var repo = new FakeTelemetryRepository();
        var writer = CreateWriter(repo, new PersistenceStatus(true), batch: 1000, flushMs: 60_000);

        await writer.StartAsync(CancellationToken.None);
        await Wait.UntilAsync(() => repo.EnsureSchemaCalls > 0);
        for (int i = 0; i < 7; i++) writer.Enqueue(Point(i));
        await writer.StopAsync(CancellationToken.None);

        repo.TotalRows.Should().Be(7);
    }

    [Fact]
    public async Task A_failing_database_marks_status_error_and_keeps_running()
    {
        var repo = new FakeTelemetryRepository { FailInserts = true };
        var status = new PersistenceStatus(true);
        var writer = CreateWriter(repo, status, batch: 5, flushMs: 50);

        await writer.StartAsync(CancellationToken.None);
        for (int i = 0; i < 5; i++) writer.Enqueue(Point(i));
        await Wait.UntilAsync(() => status.State == PersistenceStatus.Error);

        status.State.Should().Be(PersistenceStatus.Error);
        writer.ExecuteTask!.IsFaulted.Should().BeFalse("a DB outage must not crash the writer");

        // Recovers once the database is back.
        repo.FailInserts = false;
        for (int i = 0; i < 5; i++) writer.Enqueue(Point(i));
        await Wait.UntilAsync(() => repo.TotalRows == 5);
        await writer.StopAsync(CancellationToken.None);

        repo.TotalRows.Should().Be(5);
        status.State.Should().Be(PersistenceStatus.Ok);
    }

    [Fact]
    public async Task Retries_schema_creation_before_writing_after_a_failure()
    {
        var repo = new FakeTelemetryRepository { FailSchema = true };
        var writer = CreateWriter(repo, new PersistenceStatus(true), batch: 3, flushMs: 50);

        await writer.StartAsync(CancellationToken.None);
        await Wait.UntilAsync(() => repo.EnsureSchemaCalls >= 1);
        repo.FailSchema = false;

        for (int i = 0; i < 3; i++) writer.Enqueue(Point(i));
        await Wait.UntilAsync(() => repo.TotalRows == 3);
        await writer.StopAsync(CancellationToken.None);

        repo.EnsureSchemaCalls.Should().BeGreaterThanOrEqualTo(2);
        repo.TotalRows.Should().Be(3);
    }
}
