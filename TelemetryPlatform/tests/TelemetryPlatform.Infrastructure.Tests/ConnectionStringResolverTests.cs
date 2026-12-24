using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Npgsql;
using TelemetryPlatform.Infrastructure.Persistence.Postgres;
using Xunit;

namespace TelemetryPlatform.Infrastructure.Tests;

public sealed class ConnectionStringResolverTests
{
    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    [Fact]
    public void Converts_a_postgres_url_to_an_npgsql_string_with_ssl_required()
    {
        string cs = ConnectionStringResolver.ConvertDatabaseUrl(
            "postgres://app_user:s3cr%40t%3Apw@ep-cool-name-123.eu-central-1.aws.neon.tech:6543/telemetry?sslmode=require&channel_binding=require");

        var b = new NpgsqlConnectionStringBuilder(cs);
        b.Host.Should().Be("ep-cool-name-123.eu-central-1.aws.neon.tech");
        b.Port.Should().Be(6543);
        b.Database.Should().Be("telemetry");
        b.Username.Should().Be("app_user");
        b.Password.Should().Be("s3cr@t:pw", "user info is URL-decoded");
        b.SslMode.Should().Be(SslMode.Require);
    }

    [Fact]
    public void Accepts_postgresql_scheme_and_defaults_the_port()
    {
        var b = new NpgsqlConnectionStringBuilder(
            ConnectionStringResolver.ConvertDatabaseUrl("postgresql://u:p@db.example.com/mydb"));

        b.Port.Should().Be(5432);
        b.Database.Should().Be("mydb");
        b.SslMode.Should().Be(SslMode.Require);
    }

    [Fact]
    public void Reads_DATABASE_URL_when_no_connection_string_is_set()
    {
        var info = ConnectionStringResolver.Resolve(Config(("DATABASE_URL", "postgres://u:p@h:5432/d")));

        info.IsConfigured.Should().BeTrue();
        info.Source.Should().Be("DATABASE_URL");
        new NpgsqlConnectionStringBuilder(info.ConnectionString).Host.Should().Be("h");
    }

    [Fact]
    public void ConnectionStrings_TelemetryDb_wins_over_DATABASE_URL()
    {
        var info = ConnectionStringResolver.Resolve(Config(
            ("ConnectionStrings:TelemetryDb", "Host=primary;Database=d;Username=u;Password=p"),
            ("DATABASE_URL", "postgres://u:p@secondary:5432/d")));

        info.Source.Should().Be("ConnectionStrings__TelemetryDb");
        new NpgsqlConnectionStringBuilder(info.ConnectionString).Host.Should().Be("primary");
    }

    [Fact]
    public void A_url_in_ConnectionStrings_TelemetryDb_is_converted_too()
    {
        var info = ConnectionStringResolver.Resolve(Config(
            ("ConnectionStrings:TelemetryDb", "postgresql://u:p@neon-host/neondb?sslmode=require")));

        var b = new NpgsqlConnectionStringBuilder(info.ConnectionString);
        b.Host.Should().Be("neon-host");
        b.SslMode.Should().Be(SslMode.Require);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Nothing_configured_means_persistence_off(string? value)
    {
        var info = ConnectionStringResolver.Resolve(Config(("ConnectionStrings:TelemetryDb", value), ("DATABASE_URL", value)));

        info.IsConfigured.Should().BeFalse();
        info.ConnectionString.Should().BeNull();
        info.Problem.Should().BeNull();
    }

    [Fact]
    public void An_unparseable_value_is_reported_without_echoing_it()
    {
        var info = ConnectionStringResolver.Resolve(Config(("ConnectionStrings:TelemetryDb", "NotAKey=hunter2-secret")));

        info.IsConfigured.Should().BeFalse();
        info.Problem.Should().NotBeNull();
        info.Problem.Should().NotContain("hunter2");
    }
}
