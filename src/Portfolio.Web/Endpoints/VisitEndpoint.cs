using System.Text.RegularExpressions;
using Portfolio.Web.Services;

namespace Portfolio.Web.Endpoints;

/// <summary>
/// POST /api/visit: the page script's once-per-window beacon. It always answers 204 so callers learn nothing about
/// whether they counted.
/// </summary>
public static partial class VisitEndpoint
{
    public const string Path = "/api/visit";

    /// <summary>Maps the beacon endpoint.</summary>
    public static IEndpointRouteBuilder MapVisitEndpoint(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(Path, (HttpContext context, VisitorCounter counter) =>
        {
            if (IsCountable(context.Request))
            {
                counter.TryRecord(context.Connection.RemoteIpAddress);
            }

            return Results.NoContent();
        });

        return endpoints;
    }

    /// <summary>Counts only same-origin browser requests from user agents that don't identify as automation.</summary>
    public static bool IsCountable(HttpRequest request) =>
        string.Equals(request.Headers["Sec-Fetch-Site"], "same-origin", StringComparison.Ordinal)
        && !AutomationUserAgent().IsMatch(request.Headers.UserAgent.ToString());

    [GeneratedRegex("bot|crawl|spider|slurp|headless|lighthouse|pagespeed|curl|wget|python|httpclient|okhttp|^$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AutomationUserAgent();
}
