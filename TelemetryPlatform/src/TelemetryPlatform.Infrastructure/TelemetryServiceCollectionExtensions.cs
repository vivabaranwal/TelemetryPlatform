using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using TelemetryPlatform.Application.Interfaces;
using TelemetryPlatform.Application.Metrics;
using TelemetryPlatform.Application.Services;
using TelemetryPlatform.Domain.Interfaces;
using TelemetryPlatform.Infrastructure.BackgroundServices;
using TelemetryPlatform.Infrastructure.Channels;
using TelemetryPlatform.Infrastructure.Persistence;
using TelemetryPlatform.Infrastructure.Persistence.Postgres;
using TelemetryPlatform.Infrastructure.SignalR;
using TelemetryPlatform.Infrastructure.Simulation;

namespace TelemetryPlatform.Infrastructure;

/// <summary>DI registration shared by the API and tools/LoadTest, so both run the same pipeline.</summary>
public static class TelemetryServiceCollectionExtensions
{
    /// <summary>
    /// Registers channel, anomaly detection, processing worker, simulation, metrics and
    /// SignalR broadcasting. Call <c>AddSignalR()</c> separately.
    /// </summary>
    public static IServiceCollection AddTelemetryPipeline(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<TelemetryChannelOptions>(configuration.GetSection(TelemetryChannelOptions.SectionName));
        services.Configure<WorkerOptions>(configuration.GetSection(WorkerOptions.SectionName));
        services.Configure<AnomalyDetectionOptions>(configuration.GetSection(AnomalyDetectionOptions.SectionName));
        services.Configure<PersistenceOptions>(configuration.GetSection(PersistenceOptions.SectionName));
        services.Configure<SimulationOptions>(configuration.GetSection(SimulationOptions.SectionName));
        services.Configure<HubIngestionOptions>(configuration.GetSection(HubIngestionOptions.SectionName));

        services.AddSingleton(TimeProvider.System);

        services.AddSingleton<TelemetryChannelSingleton>();
        services.AddSingleton<ITelemetryChannel>(sp => sp.GetRequiredService<TelemetryChannelSingleton>());

        services.AddSingleton<IAnomalyDetector, AnomalyDetectionService>();
        services.AddSingleton<IAlertBroadcaster, HubContextAlertBroadcaster>();
        services.AddSingleton<TelemetryProcessingService>();
        services.AddSingleton<PipelineMetrics>();
        services.AddSingleton<PersistenceSampler>();
        services.AddSingleton<ConnectionTracker>();

        services.AddSingleton<SimulationService>();
        services.AddSingleton<ISimulationService>(sp => sp.GetRequiredService<SimulationService>());

        services.AddHostedService<TelemetryProcessingWorker>();
        return services;
    }

    /// <summary>Adds the once-per-second metrics frame broadcaster (API only).</summary>
    public static IServiceCollection AddTelemetryMetricsBroadcast(this IServiceCollection services)
    {
        services.AddSingleton<MetricsBroadcaster>();
        services.AddHostedService(sp => sp.GetRequiredService<MetricsBroadcaster>());
        return services;
    }

    /// <summary>
    /// Registers PostgreSQL persistence when a connection string is available; otherwise
    /// a no-op sink, so the app runs with persistence off.
    /// </summary>
    public static IServiceCollection AddTelemetryPersistence(this IServiceCollection services, DatabaseConnectionInfo db)
    {
        services.AddSingleton(new PersistenceStatus(db.IsConfigured));

        if (!db.IsConfigured)
        {
            services.AddSingleton<ITelemetrySink, NullTelemetrySink>();
            return services;
        }

        services.AddSingleton(sp =>
        {
            var builder = new NpgsqlDataSourceBuilder(db.ConnectionString);
            builder.UseLoggerFactory(sp.GetRequiredService<ILoggerFactory>());
            return builder.Build();
        });
        services.AddSingleton<ITelemetryRepository, PostgresTelemetryRepository>();
        services.AddSingleton<BulkCopyWriter>();
        services.AddSingleton<ITelemetrySink>(sp => sp.GetRequiredService<BulkCopyWriter>());
        services.AddHostedService(sp => sp.GetRequiredService<BulkCopyWriter>());
        services.AddHostedService<RetentionCleanupService>();
        return services;
    }
}
