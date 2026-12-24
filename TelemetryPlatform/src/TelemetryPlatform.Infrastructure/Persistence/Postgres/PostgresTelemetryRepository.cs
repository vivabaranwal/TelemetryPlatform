using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using TelemetryPlatform.Domain.Entities;
using TelemetryPlatform.Domain.Interfaces;

namespace TelemetryPlatform.Infrastructure.Persistence.Postgres;

/// <summary>
/// PostgreSQL implementation of <see cref="ITelemetryRepository"/>.
/// Writes use binary COPY; every other statement is fixed SQL with parameters
/// (no string concatenation of values).
/// </summary>
public sealed class PostgresTelemetryRepository : ITelemetryRepository
{
    internal const string SchemaSql = @"
        CREATE TABLE IF NOT EXISTS sensor_readings (
            id BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            timestamp_ms BIGINT NOT NULL,
            sensor_id SMALLINT NOT NULL,
            value DOUBLE PRECISION NOT NULL,
            flags SMALLINT NOT NULL
        );

        -- Time index: used by the retention DELETE and time-series reads
        CREATE INDEX IF NOT EXISTS ix_sensor_readings_timestamp ON sensor_readings (timestamp_ms);
        CREATE INDEX IF NOT EXISTS ix_sensor_readings_sensor_time ON sensor_readings (sensor_id, timestamp_ms DESC);
    ";

    private readonly NpgsqlDataSource _dataSource;
    private readonly ILogger<PostgresTelemetryRepository> _logger;

    public PostgresTelemetryRepository(NpgsqlDataSource dataSource, ILogger<PostgresTelemetryRepository> logger)
    {
        _dataSource = dataSource;
        _logger = logger;
    }

    public async Task EnsureSchemaAsync(CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = SchemaSql;
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<int> BulkInsertAsync(IReadOnlyList<SensorReading> readings, CancellationToken cancellationToken)
    {
        if (readings.Count == 0) return 0;

        try
        {
            await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);

            await using var writer = await connection.BeginBinaryImportAsync(
                "COPY sensor_readings (timestamp_ms, sensor_id, value, flags) FROM STDIN (FORMAT BINARY)",
                cancellationToken);

            foreach (var r in readings)
            {
                await writer.StartRowAsync(cancellationToken);
                await writer.WriteAsync(r.TimestampMs, NpgsqlDbType.Bigint, cancellationToken);
                await writer.WriteAsync(r.SensorId, NpgsqlDbType.Smallint, cancellationToken);
                await writer.WriteAsync(r.Value, NpgsqlDbType.Double, cancellationToken);
                await writer.WriteAsync(r.Flags, NpgsqlDbType.Smallint, cancellationToken);
            }

            ulong rowsWritten = await writer.CompleteAsync(cancellationToken);
            return (int)rowsWritten;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new TelemetryPersistenceException("Binary COPY failed", ex);
        }
    }

    public async Task<int> DeleteOlderThanAsync(long cutoffUnixMs, CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM sensor_readings WHERE timestamp_ms < @cutoff";
        cmd.Parameters.Add(new NpgsqlParameter<long>("cutoff", NpgsqlDbType.Bigint) { TypedValue = cutoffUnixMs });
        return await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<long> GetTotalCountAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT reltuples::bigint AS estimate FROM pg_class WHERE relname = 'sensor_readings';";

            var result = await cmd.ExecuteScalarAsync(cancellationToken);
            return result is long count ? count : 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to get total count estimate.");
            return -1;
        }
    }
}
