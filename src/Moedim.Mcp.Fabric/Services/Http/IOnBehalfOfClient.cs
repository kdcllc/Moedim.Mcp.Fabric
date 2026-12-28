using Azure.Core;

namespace Moedim.Mcp.Fabric.Services.Http;

/// <summary>
/// Exchanges a validated user token for a downstream access token with the On-Behalf-Of flow.
/// </summary>
public interface IOnBehalfOfClient
{
    /// <summary>
    /// Acquires a delegated token on behalf of the user who presented <paramref name="userAssertion"/>.
    /// </summary>
    /// <param name="userAssertion">The validated incoming bearer token.</param>
    /// <param name="scopes">The downstream scopes.</param>
    /// <param name="forceRefresh">Whether to bypass the token cache.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The downstream access token.</returns>
    Task<AccessToken> AcquireTokenOnBehalfOfAsync(
        string userAssertion,
        IReadOnlyList<string> scopes,
        bool forceRefresh,
        CancellationToken cancellationToken);
}
