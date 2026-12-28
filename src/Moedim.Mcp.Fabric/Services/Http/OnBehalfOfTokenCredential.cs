using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Azure.Core;
using Azure.Identity;

namespace Moedim.Mcp.Fabric.Services.Http;

/// <summary>
/// Credential that exchanges the current request's user token for a downstream token. It holds no token
/// cache of its own (the cache of <see cref="IOnBehalfOfClient"/> is partitioned per user) and it never
/// falls back to a server credential. Do not wrap it in <see cref="CachingTokenCredential"/>, which caches
/// by scope only and would share one user's token with another.
/// </summary>
public sealed class OnBehalfOfTokenCredential : TokenCredential, ITokenCacheInvalidator
{
    private const string NoUserTokenMessage = "No authenticated user token is available for the On-Behalf-Of exchange.";

    private readonly IOnBehalfOfClient _client;
    private readonly IUserAssertionAccessor _accessor;

    // Keys are hashes: raw user tokens are never retained.
    private readonly ConcurrentDictionary<string, byte> _invalidated = new(StringComparer.Ordinal);

    /// <summary>
    /// Initializes a new instance of the <see cref="OnBehalfOfTokenCredential"/> class.
    /// </summary>
    /// <param name="client">The On-Behalf-Of client</param>
    /// <param name="accessor">The accessor of the current user's token</param>
    public OnBehalfOfTokenCredential(IOnBehalfOfClient client, IUserAssertionAccessor accessor)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(accessor);

        _client = client;
        _accessor = accessor;
    }

    /// <inheritdoc />
    public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
        // Task.Run starts the exchange without the caller's synchronization context, so blocking cannot
        // deadlock. The execution context, and with it the current HttpContext, still flows.
        => Task.Run(() => GetTokenAsync(requestContext, cancellationToken).AsTask(), cancellationToken)
            .GetAwaiter()
            .GetResult();

    /// <inheritdoc />
    public override async ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken)
    {
        var assertion = _accessor.GetUserAssertion();
        if (string.IsNullOrEmpty(assertion))
        {
            throw new AuthenticationFailedException(NoUserTokenMessage);
        }

        var key = CreateKey(assertion, requestContext);
        var forceRefresh = _invalidated.TryRemove(key, out _);

        try
        {
            return await _client
                .AcquireTokenOnBehalfOfAsync(assertion, requestContext.Scopes, forceRefresh, cancellationToken)
                .ConfigureAwait(false);
        }
        catch when (forceRefresh)
        {
            // Nothing was acquired, so the next attempt must still bypass the cache.
            _invalidated.TryAdd(key, 0);
            throw;
        }
    }

    /// <inheritdoc />
    public void Invalidate(TokenRequestContext requestContext)
    {
        var assertion = _accessor.GetUserAssertion();
        if (!string.IsNullOrEmpty(assertion))
        {
            _invalidated.TryAdd(CreateKey(assertion, requestContext), 0);
        }
    }

    private static string CreateKey(string assertion, TokenRequestContext requestContext)
        => Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{assertion}|{string.Join(' ', requestContext.Scopes)}")));
}
