using Microsoft.Extensions.Configuration;
using Npgsql;

namespace TelemetryPlatform.Infrastructure.Persistence.Postgres;

/// <summary>Result of looking for a database connection string in configuration.</summary>
/// <param name="ConnectionString">Npgsql key=value connection string, or null when none is usable.</param>
/// <param name="Source">Which setting it came from (never the value itself).</param>
/// <param name="Problem">Why a setting was present but unusable, or null.</param>
public sealed record DatabaseConnectionInfo(string? ConnectionString, string? Source, string? Problem)
{
    public bool IsConfigured => ConnectionString is not null;
}

/// <summary>
/// Finds the PostgreSQL connection string:
///   1. ConnectionStrings:TelemetryDb (env var ConnectionStrings__TelemetryDb)
///   2. DATABASE_URL
/// Either may be an Npgsql key=value string or a postgres:// / postgresql:// URL
/// (the form Neon and most hosts show). URLs are converted to Npgsql form with
/// SSL Mode=Require.
/// </summary>
public static class ConnectionStringResolver
{
    public const string ConnectionStringName = "TelemetryDb";
    public const string DatabaseUrlKey = "DATABASE_URL";

    public static DatabaseConnectionInfo Resolve(IConfiguration configuration)
    {
        var candidates = new (string Source, string? Value)[]
        {
            ("ConnectionStrings__TelemetryDb", configuration.GetConnectionString(ConnectionStringName)),
            (DatabaseUrlKey, configuration[DatabaseUrlKey]),
        };

        string? firstProblem = null;
        foreach (var (source, value) in candidates)
        {
            if (string.IsNullOrWhiteSpace(value)) continue;

            if (TryNormalize(value.Trim(), out var normalized, out var problem))
                return new DatabaseConnectionInfo(normalized, source, null);

            firstProblem ??= $"{source} is set but could not be parsed: {problem}";
        }

        return new DatabaseConnectionInfo(null, null, firstProblem);
    }

    /// <summary>
    /// Accepts a URL (postgres://user:pass@host:port/db?sslmode=...) or an Npgsql
    /// connection string and returns a validated Npgsql connection string.
    /// </summary>
    public static bool TryNormalize(string value, out string? connectionString, out string? problem)
    {
        connectionString = null;
        problem = null;

        try
        {
            if (IsUrl(value))
            {
                connectionString = ConvertDatabaseUrl(value);
                return true;
            }

            // Validates the key=value form (throws on unknown keywords).
            var builder = new NpgsqlConnectionStringBuilder(value);
            if (string.IsNullOrWhiteSpace(builder.Host))
            {
                problem = "no Host";
                return false;
            }
            connectionString = builder.ConnectionString;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or UriFormatException)
        {
            // Do not echo the value: it may hold a password.
            problem = ex.GetType().Name;
            return false;
        }
    }

    public static bool IsUrl(string value) =>
        value.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) ||
        value.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Converts postgres://user:password@host:port/database?query to an Npgsql
    /// connection string with SSL Mode=Require. User name and password are URL-decoded.
    /// </summary>
    public static string ConvertDatabaseUrl(string url)
    {
        if (!IsUrl(url))
            throw new FormatException("Expected a postgres:// or postgresql:// URL.");

        var uri = new Uri(url);
        if (string.IsNullOrEmpty(uri.Host))
            throw new FormatException("URL has no host.");

        string userInfo = uri.UserInfo;
        string? user = null, password = null;
        if (!string.IsNullOrEmpty(userInfo))
        {
            int colon = userInfo.IndexOf(':');
            user = Uri.UnescapeDataString(colon >= 0 ? userInfo[..colon] : userInfo);
            if (colon >= 0) password = Uri.UnescapeDataString(userInfo[(colon + 1)..]);
        }

        string database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort || uri.Port <= 0 ? 5432 : uri.Port,
            SslMode = SslMode.Require,
        };
        if (!string.IsNullOrEmpty(database)) builder.Database = database;
        if (!string.IsNullOrEmpty(user)) builder.Username = user;
        if (password is not null) builder.Password = password;

        return builder.ConnectionString;
    }
}
