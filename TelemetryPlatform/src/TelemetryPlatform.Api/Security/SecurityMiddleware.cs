using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace TelemetryPlatform.Api.Security;

/// <summary>Adds standard security headers to every response.</summary>
public sealed class SecurityHeadersMiddleware
{
    private readonly RequestDelegate _next;
    private readonly bool _sendHsts;

    public SecurityHeadersMiddleware(RequestDelegate next, IWebHostEnvironment env)
    {
        _next = next;
        _sendHsts = !env.IsDevelopment();
    }

    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var h = context.Response.Headers;
            h["X-Content-Type-Options"] = "nosniff";
            h["X-Frame-Options"] = "DENY";
            h["Referrer-Policy"] = "no-referrer";
            h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";

            // The API serves JSON only; Swagger UI (if enabled) needs scripts and styles.
            if (!context.Request.Path.StartsWithSegments("/swagger"))
                h["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";

            if (_sendHsts && context.Request.IsHttps)
                h["Strict-Transport-Security"] = "max-age=31536000";
            return Task.CompletedTask;
        });

        return _next(context);
    }
}

/// <summary>
/// Server-wide request body limit (in addition to Kestrel's MaxRequestBodySize):
/// rejects a declared oversized body with 413 before any endpoint runs, and caps
/// chunked bodies for everything downstream.
/// </summary>
public sealed class RequestBodyLimitMiddleware
{
    private readonly RequestDelegate _next;
    private readonly long _maxBytes;

    public RequestBodyLimitMiddleware(RequestDelegate next, long maxBytes)
    {
        _next = next;
        _maxBytes = maxBytes;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.ContentLength is long length && length > _maxBytes)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            await context.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = StatusCodes.Status413PayloadTooLarge,
                Title = "Request body too large",
                Detail = $"Request bodies are limited to {_maxBytes} bytes.",
            }, options: null, contentType: "application/problem+json");
            return;
        }

        var feature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false } && (feature.MaxRequestBodySize is null || feature.MaxRequestBodySize > _maxBytes))
            feature.MaxRequestBodySize = _maxBytes;

        await _next(context);
    }
}
