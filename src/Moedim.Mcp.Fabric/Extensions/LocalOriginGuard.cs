using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Moedim.Mcp.Fabric.Extensions;

/// <summary>
/// Rejects HTTP requests sent by browsers from non-local origins, which protects
/// the localhost endpoint against DNS rebinding and cross-site requests.
/// </summary>
public static class LocalOriginGuard
{
    /// <summary>
    /// Adds middleware that returns 403 for requests whose <c>Origin</c> header is not a loopback host.
    /// Requests without an <c>Origin</c> header pass through.
    /// </summary>
    /// <param name="app">The application builder.</param>
    /// <returns>The application builder.</returns>
    public static IApplicationBuilder UseLocalOriginGuard(this IApplicationBuilder app)
        => app.UseLocalOriginGuard([]);

    /// <summary>
    /// Adds middleware that returns 403 for requests whose <c>Origin</c> header is neither a loopback host nor one
    /// of the allowed origins (same scheme, host and port). Requests without an <c>Origin</c> header pass through.
    /// </summary>
    /// <param name="app">The application builder.</param>
    /// <param name="allowedOrigins">The absolute origins accepted besides the loopback ones.</param>
    /// <returns>The application builder.</returns>
    public static IApplicationBuilder UseLocalOriginGuard(
        this IApplicationBuilder app,
        IReadOnlyCollection<string> allowedOrigins)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(allowedOrigins);

        // Invalid entries are skipped, not thrown on: options validation reports them when the host starts.
        var allowed = allowedOrigins
            .Select(value => Uri.TryCreate(value, UriKind.Absolute, out var entry) ? entry : null)
            .OfType<Uri>()
            .ToArray();

        return app.Use(async (context, next) =>
        {
            if (context.Request.Headers.TryGetValue("Origin", out var origin) && !IsAllowedOrigin(origin, allowed))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.ContentType = "text/plain";
                await context.Response.WriteAsync("Forbidden: origin not allowed.", context.RequestAborted).ConfigureAwait(false);
                return;
            }

            await next(context).ConfigureAwait(false);
        });
    }

    private static bool IsAllowedOrigin(StringValues origin, Uri[] allowed) =>
        origin.Count == 1
        && Uri.TryCreate(origin[0], UriKind.Absolute, out var uri)
        && (uri.Host is "localhost" or "127.0.0.1" or "[::1]"
            || allowed.Any(entry => string.Equals(entry.Scheme, uri.Scheme, StringComparison.OrdinalIgnoreCase)
                && string.Equals(entry.Host, uri.Host, StringComparison.OrdinalIgnoreCase)
                && entry.Port == uri.Port));
}
