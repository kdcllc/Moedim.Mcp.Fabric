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

    private const int MaxInvalidations = 10_000;
    private static readonly TimeSpan InvalidationLifetime = TimeSpan.FromMinutes(10);

    private readonly IOnBehalfOfClient _client;
    private readonly IUserAssertionAccessor _accessor;

    private readonly TimeProvider _timeProvider;

    // Keys are hashes: raw user tokens are never retained. The list is in flagging order, so the oldest
    // (and therefore first to expire) entry is always at the head.
    private readonly Dictionary<string, LinkedListNode<(string Key, DateTimeOffset FlaggedAt)>> _invalidated = new(StringComparer.Ordinal);
    private readonly LinkedList<(string Key, DateTimeOffset FlaggedAt)> _invalidationOrder = new();
    private readonly Lock _sync = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="OnBehalfOfTokenCredential"/> class.
    /// </summary>
    /// <param name="client">The On-Behalf-Of client</param>
    /// <param name="accessor">The accessor of the current user's token</param>
    /// <param name="timeProvider">The clock that expires invalidation flags; the system clock when null</param>
    public OnBehalfOfTokenCredential(IOnBehalfOfClient client, IUserAssertionAccessor accessor, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(accessor);

        _client = client;
        _accessor = accessor;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Gets the number of retained invalidation flags.
    /// </summary>
    internal int InvalidationCount
    {
        get
        {
            lock (_sync)
            {
                return _invalidated.Count;
            }
        }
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
        var forceRefresh = TryConsumeInvalidation(key);

        try
        {
            return await _client
                .AcquireTokenOnBehalfOfAsync(assertion, requestContext.Scopes, forceRefresh, cancellationToken)
                .ConfigureAwait(false);
        }
        catch when (forceRefresh)
        {
            // Nothing was acquired, so the next attempt must still bypass the cache.
            Flag(key);
            throw;
        }
    }

    /// <inheritdoc />
    public void Invalidate(TokenRequestContext requestContext)
    {
        var assertion = _accessor.GetUserAssertion();
        if (!string.IsNullOrEmpty(assertion))
        {
            Flag(CreateKey(assertion, requestContext));
        }
    }

    private void Flag(string key)
    {
        lock (_sync)
        {
            var now = _timeProvider.GetUtcNow();
            Remove(key);
            _invalidated[key] = _invalidationOrder.AddLast((key, now));

            while (_invalidationOrder.First is { } oldest
                && (_invalidated.Count > MaxInvalidations || now - oldest.Value.FlaggedAt >= InvalidationLifetime))
            {
                Remove(oldest.Value.Key);
            }
        }
    }

    private bool TryConsumeInvalidation(string key)
    {
        lock (_sync)
        {
            return Remove(key) is { } flaggedAt && _timeProvider.GetUtcNow() - flaggedAt < InvalidationLifetime;
        }
    }

    // Callers hold _sync.
    private DateTimeOffset? Remove(string key)
    {
        if (!_invalidated.Remove(key, out var node))
        {
            return null;
        }

        _invalidationOrder.Remove(node);
        return node.Value.FlaggedAt;
    }

    private static string CreateKey(string assertion, TokenRequestContext requestContext)
        => Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{assertion}|{string.Join(' ', requestContext.Scopes)}")));
}
