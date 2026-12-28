using Microsoft.AspNetCore.Http;

namespace Moedim.Mcp.Fabric.Services.Http;

/// <summary>
/// Reads the bearer token of the current HTTP request, but only after authentication has validated it.
/// </summary>
public sealed class HttpContextUserAssertionAccessor : IUserAssertionAccessor
{
    private const string BearerPrefix = "Bearer ";

    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>
    /// Initializes a new instance of the <see cref="HttpContextUserAssertionAccessor"/> class.
    /// </summary>
    /// <param name="httpContextAccessor">The HTTP context accessor</param>
    public HttpContextUserAssertionAccessor(IHttpContextAccessor httpContextAccessor)
    {
        ArgumentNullException.ThrowIfNull(httpContextAccessor);

        _httpContextAccessor = httpContextAccessor;
    }

    /// <inheritdoc />
    public string? GetUserAssertion()
    {
        var context = _httpContextAccessor.HttpContext;
        if (context?.User.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var header = context.Request.Headers.Authorization.ToString();
        if (!header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var token = header[BearerPrefix.Length..].Trim();
        return token.Length > 0 ? token : null;
    }
}
