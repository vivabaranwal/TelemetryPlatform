using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace TelemetryPlatform.Api.Tests;

/// <summary>
/// Boots the real API in-memory in the Production environment, with no database.
/// Extra configuration and service overrides can be passed per test.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> _settings;
    private readonly Action<IServiceCollection>? _services;

    public ApiFactory(Dictionary<string, string?>? settings = null, Action<IServiceCollection>? services = null)
    {
        _settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:TelemetryDb"] = "",
            ["DATABASE_URL"] = "",
            ["Logging:File:Enabled"] = "false",
            ["AllowedOrigins:Frontend"] = "https://telemetry-dashboard.vercel.app",
            ["Cors:VercelProjectName"] = "telemetry-dashboard",
            ["Cors:VercelTeamSlug"] = "vivabaranwals-projects",
        };
        foreach (var (k, v) in settings ?? new()) _settings[k] = v;
        _services = services;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        // UseSetting (not ConfigureAppConfiguration) so Program.cs sees the values while it
        // is still building the app: minimal hosting reads configuration before Build().
        foreach (var (key, value) in _settings)
            builder.UseSetting(key, value);
        if (_services is not null) builder.ConfigureServices(_services);
    }
}
