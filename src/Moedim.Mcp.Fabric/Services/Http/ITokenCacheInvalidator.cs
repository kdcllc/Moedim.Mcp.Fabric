using Azure.Core;

namespace Moedim.Mcp.Fabric.Services.Http;

/// <summary>
/// Removes cached access tokens.
/// </summary>
public interface ITokenCacheInvalidator
{
    /// <summary>
    /// Drops any cached token for the request context so the next request fetches a fresh token.
    /// </summary>
    /// <param name="requestContext">The token request context.</param>
    void Invalidate(TokenRequestContext requestContext);
}
