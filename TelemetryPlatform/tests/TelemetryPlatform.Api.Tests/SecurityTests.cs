using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using TelemetryPlatform.Api.Security;
using TelemetryPlatform.Infrastructure.Simulation;
using Xunit;

namespace TelemetryPlatform.Api.Tests;

public sealed class HealthTests
{
    [Fact]
    public async Task Health_answers_without_a_database_and_says_so()
    {
        await using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await client.GetAsync("/health");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        json.RootElement.GetProperty("status").GetString().Should().Be("Healthy");
        json.RootElement.GetProperty("db").GetString().Should().Be("not configured");
    }

    [Fact]
    public async Task Responses_carry_security_headers()
    {
        await using var factory = new ApiFactory();
        var response = await factory.CreateClient().GetAsync("/health");

        response.Headers.GetValues("X-Content-Type-Options").Should().ContainSingle("nosniff");
        response.Headers.GetValues("X-Frame-Options").Should().ContainSingle("DENY");
        response.Headers.GetValues("Referrer-Policy").Should().ContainSingle("no-referrer");
        response.Headers.GetValues("Content-Security-Policy").Single().Should().Contain("frame-ancestors 'none'");
    }

    [Fact]
    public async Task Swagger_is_off_in_production_by_default()
    {
        await using var factory = new ApiFactory();
        var response = await factory.CreateClient().GetAsync("/swagger/v1/swagger.json");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Swagger_can_be_switched_on_by_env()
    {
        await using var factory = new ApiFactory(new() { ["Api:EnableSwagger"] = "true" });
        var response = await factory.CreateClient().GetAsync("/swagger/v1/swagger.json");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}

public sealed class RequestLimitTests
{
    [Fact]
    public async Task Oversized_body_is_rejected_with_413()
    {
        await using var factory = new ApiFactory(new() { ["Server:MaxRequestBodyBytes"] = "1024" });
        var client = factory.CreateClient();

        var content = new ByteArrayContent(new byte[64 * 1024]);
        content.Headers.ContentType = new("application/json");
        var response = await client.PostAsync("/api/simulation/start", content);

        response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Request body too large");
    }

    [Fact]
    public async Task Simulation_start_is_rate_limited_per_client_with_a_friendly_429()
    {
        await using var factory = new ApiFactory(new() { ["RateLimiting:SimulationPermitsPerMinute"] = "2" });
        var client = factory.CreateClient();

        var first = await client.PostAsync("/api/simulation/start", null);
        var second = await client.PostAsync("/api/simulation/stop", null);
        var third = await client.PostAsync("/api/simulation/start", null);

        first.StatusCode.Should().Be(HttpStatusCode.OK);
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        third.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        third.Headers.Contains("Retry-After").Should().BeTrue();
        (await third.Content.ReadAsStringAsync()).Should().Contain("Please wait a minute");
    }

    [Fact]
    public async Task Health_is_never_rate_limited()
    {
        await using var factory = new ApiFactory(new() { ["RateLimiting:GlobalPermitsPerMinute"] = "2" });
        var client = factory.CreateClient();

        for (int i = 0; i < 5; i++)
            (await client.GetAsync("/health")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await client.GetAsync("/api/simulation/status")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/api/simulation/status")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/api/simulation/status")).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }
}

public sealed class CorsTests
{
    private static HttpRequestMessage Preflight(string origin, string path = "/hubs/telemetry/negotiate")
    {
        var request = new HttpRequestMessage(HttpMethod.Options, path);
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "x-requested-with,x-signalr-user-agent");
        return request;
    }

    [Theory]
    [InlineData("https://telemetry-dashboard.vercel.app")]
    [InlineData("https://telemetry-dashboard-a1b2c3d4e-vivabaranwals-projects.vercel.app")]
    public async Task Allows_the_frontend_and_its_vercel_previews_with_credentials(string origin)
    {
        await using var factory = new ApiFactory();
        var response = await factory.CreateClient().SendAsync(Preflight(origin));

        response.Headers.GetValues("Access-Control-Allow-Origin").Should().ContainSingle(origin);
        response.Headers.GetValues("Access-Control-Allow-Credentials").Should().ContainSingle("true");
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("https://telemetry-dashboard.vercel.app.evil.example")]
    [InlineData("https://other-project-a1b2c3d4e-vivabaranwals-projects.vercel.app")]
    [InlineData("https://telemetry-dashboard-a1b2c3d4e-someone-else.vercel.app")]
    [InlineData("https://telemetry-dashboard-a1b2c3d4e-x-vivabaranwals-projects.vercel.app")]
    [InlineData("http://telemetry-dashboard-a1b2c3d4e-vivabaranwals-projects.vercel.app")]
    [InlineData("http://localhost:5173")]
    public async Task Refuses_unknown_origins(string origin)
    {
        await using var factory = new ApiFactory();
        var response = await factory.CreateClient().SendAsync(Preflight(origin));

        response.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    [Fact]
    public async Task Simple_get_from_unknown_origin_gets_no_cors_header()
    {
        await using var factory = new ApiFactory();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/simulation/status");
        request.Headers.Add("Origin", "https://evil.example");

        var response = await factory.CreateClient().SendAsync(request);

        response.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
        response.Headers.Contains("Access-Control-Allow-Credentials").Should().BeFalse();
    }

    [Fact]
    public void Policy_never_allows_a_wildcard()
    {
        var policy = new FrontendOriginPolicy(new[] { "https://a.example" }, "telemetry-dashboard", "vivabaranwals-projects");
        policy.IsAllowed("*").Should().BeFalse();
        policy.IsAllowed(null).Should().BeFalse();
        policy.IsAllowed("https://a.example/").Should().BeTrue("a trailing slash is normalised");
    }
}

public sealed class ErrorResponseTests
{
    [Fact]
    public async Task Server_errors_return_problem_details_without_stack_trace_or_paths()
    {
        var failing = Substitute.For<ISimulationService>();
        failing.GetStatus().Returns(_ => throw new InvalidOperationException(
            "boom at /home/secret/project/SimulationService.cs line 42"));

        await using var factory = new ApiFactory(services: s =>
        {
            s.RemoveAll<ISimulationService>();
            s.AddSingleton(failing);
        });

        var response = await factory.CreateClient().GetAsync("/api/simulation/status");
        string body = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        body.Should().NotContain("boom");
        body.Should().NotContain("/home/secret");
        body.Should().NotContain("InvalidOperationException");
        body.Should().NotContainAny(" at TelemetryPlatform", "StackTrace", ".cs:line");
    }

    [Fact]
    public async Task Unknown_route_is_a_plain_404()
    {
        await using var factory = new ApiFactory();
        var response = await factory.CreateClient().GetAsync("/api/does-not-exist");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Wrong_method_is_rejected()
    {
        await using var factory = new ApiFactory();
        var response = await factory.CreateClient().GetAsync("/api/simulation/start");
        response.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
    }
}

public sealed class SimulationApiTests
{
    [Fact]
    public async Task Start_stop_and_status_round_trip()
    {
        await using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var start = await client.PostAsync("/api/simulation/start", null);
        start.StatusCode.Should().Be(HttpStatusCode.OK);
        (await start.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("isRunning").GetBoolean().Should().BeTrue();

        (await client.PostAsync("/api/simulation/start", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var stop = await client.PostAsync("/api/simulation/stop", null);
        var stopJson = await stop.Content.ReadFromJsonAsync<JsonElement>();
        stopJson.GetProperty("isRunning").GetBoolean().Should().BeFalse();
        stopJson.GetProperty("stopReason").GetString().Should().Be("stopped");
        stopJson.GetProperty("maxMinutes").GetDouble().Should().Be(15);
    }
}
