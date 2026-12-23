using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Serilog;
using Serilog.Events;
using TelemetryPlatform.Api.Security;
using TelemetryPlatform.Infrastructure;
using TelemetryPlatform.Infrastructure.Persistence.Postgres;
using TelemetryPlatform.Infrastructure.SignalR;

// Plain (non-reloadable) bootstrap logger so startup errors are visible.
// UseSerilog below replaces it once configuration is loaded.
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateLogger();

try
{
    Log.Information("Starting TelemetryPlatform API...");

    // CreateBuilder loads user secrets in Development only (UserSecretsId in the csproj).
    var builder = WebApplication.CreateBuilder(args);
    var config = builder.Configuration;
    bool isDevelopment = builder.Environment.IsDevelopment();
    bool inContainer = string.Equals(
        Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase);

    // ── Port: $PORT (Render) → else ASPNETCORE_URLS if set → else 8080 ──────────
    string? portVar = Environment.GetEnvironmentVariable("PORT");
    if (int.TryParse(portVar, out int port) && port is > 0 and < 65536)
        builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
    else if (string.IsNullOrWhiteSpace(config["urls"]))
        builder.WebHost.UseUrls("http://0.0.0.0:8080");

    // ── Kestrel limits (server level) ─────────────────────────────────────────
    long maxBodyBytes = Math.Max(1024, config.GetValue<long>("Server:MaxRequestBodyBytes", 16 * 1024));
    builder.WebHost.ConfigureKestrel(o =>
    {
        o.AddServerHeader = false;
        o.Limits.MaxRequestBodySize = maxBodyBytes;
        o.Limits.MaxConcurrentUpgradedConnections = config.GetValue<long?>("Server:MaxWebSocketConnections", 200);
    });

    // ── Serilog: console always; rolling file only outside containers ─────────
    builder.Host.UseSerilog((ctx, services, lc) =>
    {
        lc.ReadFrom.Configuration(ctx.Configuration)
          .ReadFrom.Services(services)
          .Enrich.FromLogContext()
          .WriteTo.Console(
              outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}");

        if (!inContainer && ctx.Configuration.GetValue("Logging:File:Enabled", true))
        {
            lc.WriteTo.File(
                path: "logs/telemetry-.log",
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7);
        }
    });

    // ── Database (optional) ───────────────────────────────────────────────────
    var db = ConnectionStringResolver.Resolve(config);
    if (db.IsConfigured)
        Log.Information("Persistence on (connection string from {Source}).", db.Source);
    else if (db.Problem is not null)
        Log.Warning("Persistence OFF: {Problem}. The app runs without storing data.", db.Problem);
    else
        Log.Warning("Persistence OFF: no database configured (set ConnectionStrings__TelemetryDb or DATABASE_URL). " +
                    "Live charts and alerts still work; nothing is stored.");

    // ── Pipeline, persistence, SignalR ────────────────────────────────────────
    builder.Services
        .AddTelemetryPipeline(config)
        .AddTelemetryMetricsBroadcast()
        .AddTelemetryPersistence(db);

    builder.Services.AddSignalR(options =>
    {
        options.EnableDetailedErrors = isDevelopment;
        options.MaximumReceiveMessageSize = 4 * 1024; // the only inbound message is a small packet
        options.ClientTimeoutInterval = TimeSpan.FromSeconds(30);
        options.KeepAliveInterval = TimeSpan.FromSeconds(15);
    });

    // ── MVC, problem details, Swagger (dev or Api__EnableSwagger=true) ────────
    builder.Services.AddControllers();
    builder.Services.AddProblemDetails();

    bool swaggerEnabled = config.GetValue("Api:EnableSwagger", isDevelopment);
    if (swaggerEnabled)
    {
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(c =>
            c.SwaggerDoc("v1", new() { Title = "TelemetryPlatform API", Version = "v1" }));
    }

    // ── CORS: real frontend origins + this project's Vercel previews ──────────
    var originPolicy = FrontendOriginPolicy.FromConfiguration(config, isDevelopment);
    builder.Services.AddSingleton(originPolicy);
    builder.Services.AddCors(options =>
    {
        options.AddPolicy(CorsPolicyName, policy =>
        {
            policy.SetIsOriginAllowed(originPolicy.IsAllowed)
                  .AllowAnyHeader()
                  .WithMethods("GET", "POST")
                  .AllowCredentials(); // SignalR sends credentials; never combined with "*"
        });
    });
    Log.Information("CORS: {Count} exact origin(s); Vercel previews: {Pattern}",
        originPolicy.ExactOrigins.Count, originPolicy.PreviewPattern ?? "off");

    // ── Rate limiting (per client IP) ─────────────────────────────────────────
    int globalPerMinute = Math.Max(1, config.GetValue("RateLimiting:GlobalPermitsPerMinute", 300));
    int simulationPerMinute = Math.Max(1, config.GetValue("RateLimiting:SimulationPermitsPerMinute", 10));

    builder.Services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

        options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        {
            // Health checks (Render, the dashboard's wake-up poll) are never limited.
            if (ctx.Request.Path.StartsWithSegments("/health"))
                return RateLimitPartition.GetNoLimiter("health");

            return RateLimitPartition.GetFixedWindowLimiter(ClientKey(ctx), _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = globalPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            });
        });

        // Starting/stopping the simulation makes the server write to the database.
        options.AddPolicy(SimulationRatePolicy, ctx =>
            RateLimitPartition.GetFixedWindowLimiter(ClientKey(ctx), _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = simulationPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

        options.OnRejected = async (context, token) =>
        {
            if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();

            await context.HttpContext.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too many requests",
                Detail = "You're doing that too often. Please wait a minute and try again.",
            }, options: null, contentType: "application/problem+json", cancellationToken: token);
        };
    });

    // ── Build ─────────────────────────────────────────────────────────────────
    var app = builder.Build();

    if (isDevelopment)
    {
        app.UseDeveloperExceptionPage();
    }
    else
    {
        // ProblemDetails without exception text or stack traces.
        app.UseExceptionHandler();
    }
    app.UseStatusCodePages();

    app.UseMiddleware<SecurityHeadersMiddleware>();
    app.UseMiddleware<RequestBodyLimitMiddleware>(maxBodyBytes);

    app.UseSerilogRequestLogging(o =>
    {
        // Health checks hit every few seconds; keep them out of the logs.
        o.GetLevel = (ctx, _, ex) =>
            ex is not null || ctx.Response.StatusCode >= 500 ? LogEventLevel.Error
            : ctx.Request.Path.StartsWithSegments("/health") ? LogEventLevel.Verbose
            : LogEventLevel.Information;
    });

    app.UseRouting();
    app.UseCors(CorsPolicyName);
    app.UseRateLimiter();

    if (swaggerEnabled)
    {
        app.UseSwagger();
        app.UseSwaggerUI();
    }

    app.MapControllers();
    app.MapHub<TelemetryHub>("/hubs/telemetry");

    app.Run();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "TelemetryPlatform API crashed during startup.");
    return 1;
}
finally
{
    Log.CloseAndFlush();
}

return 0;

static string ClientKey(HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";

/// <summary>Entry point; partial so integration tests can use WebApplicationFactory.</summary>
public partial class Program
{
    public const string CorsPolicyName = "Frontend";
    public const string SimulationRatePolicy = "simulation";
}
