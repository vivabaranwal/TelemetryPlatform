using System.Text.RegularExpressions;

namespace TelemetryPlatform.Api.Security;

/// <summary>
/// Decides which browser origins may call the API and open the SignalR hub with credentials.
///
/// Allowed:
///   - every origin listed in AllowedOrigins:Frontend (comma separated, exact match),
///   - Vercel preview deployments of one project in one Vercel scope:
///       https://{Cors:VercelProjectName}-{hash}-{Cors:VercelTeamSlug}.vercel.app
///   - http://localhost:5173 / :4173 / :3000, in Development only.
///
/// The preview pattern only accepts a hyphen-free hash between the project and scope,
/// so another Vercel account cannot produce a matching host name.
/// </summary>
public sealed class FrontendOriginPolicy
{
    private static readonly string[] DevelopmentOrigins =
    {
        "http://localhost:5173",
        "http://localhost:4173",
        "http://localhost:3000",
        "http://127.0.0.1:5173",
    };

    private readonly HashSet<string> _exact;
    private readonly Regex? _preview;

    public FrontendOriginPolicy(IEnumerable<string> exactOrigins, string? vercelProject, string? vercelScope)
    {
        _exact = new HashSet<string>(
            exactOrigins.Select(Normalize).Where(o => o.Length > 0),
            StringComparer.OrdinalIgnoreCase);

        if (IsSlug(vercelProject) && IsSlug(vercelScope))
        {
            _preview = new Regex(
                $"^https://{Regex.Escape(vercelProject!)}-[a-z0-9]{{7,12}}-{Regex.Escape(vercelScope!)}\\.vercel\\.app$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(50));
        }
    }

    public IReadOnlyCollection<string> ExactOrigins => _exact;

    public string? PreviewPattern => _preview?.ToString();

    public bool IsAllowed(string? origin)
    {
        if (string.IsNullOrWhiteSpace(origin)) return false;
        string normalized = Normalize(origin);
        if (_exact.Contains(normalized)) return true;
        return _preview is not null && _preview.IsMatch(normalized);
    }

    public static FrontendOriginPolicy FromConfiguration(IConfiguration configuration, bool isDevelopment)
    {
        var exact = (configuration["AllowedOrigins:Frontend"] ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        if (isDevelopment) exact.AddRange(DevelopmentOrigins);

        bool previews = configuration.GetValue("Cors:AllowVercelPreviews", true);
        return new FrontendOriginPolicy(
            exact,
            previews ? configuration["Cors:VercelProjectName"] : null,
            previews ? configuration["Cors:VercelTeamSlug"] : null);
    }

    private static string Normalize(string origin) => origin.Trim().TrimEnd('/');

    private static bool IsSlug(string? value) =>
        !string.IsNullOrWhiteSpace(value) && Regex.IsMatch(value, "^[a-z0-9][a-z0-9-]{0,99}$", RegexOptions.IgnoreCase);
}
