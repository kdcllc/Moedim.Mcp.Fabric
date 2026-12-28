using System.Collections.Concurrent;
using Azure.Core;

namespace Moedim.Mcp.Fabric.Services.Http;

/// <summary>
/// Thread-safe decorator that caches access tokens per scopes, claims, tenant and CAE flag.
/// A request that carries claims (a claims challenge) always fetches a fresh token.
/// Some Azure.Identity credentials (Azure CLI, Azure Developer CLI, Azure PowerShell) do not cache tokens themselves.
/// </summary>
public sealed class CachingTokenCredential : TokenCredential, ITokenCacheInvalidator
{
    private static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(5);

    private readonly TokenCredential _inner;
    private readonly ConcurrentDictionary<string, AccessToken> _tokens = new(StringComparer.Ordinal);

    // One lock per key, so a slow fetch for one audience does not block the others.
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.Ordinal);

    /// <summary>
    /// Initializes a new instance of the <see cref="CachingTokenCredential"/> class.
    /// </summary>
    /// <param name="inner">The credential that issues tokens</param>
    public CachingTokenCredential(TokenCredential inner)
    {
        ArgumentNullException.ThrowIfNull(inner);

        _inner = inner;
    }

    /// <inheritdoc />
    public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
    {
        var key = CreateKey(requestContext);
        var useCache = string.IsNullOrEmpty(requestContext.Claims);
        AccessToken token;
        if (useCache && TryGetFresh(key, out token))
        {
            return token;
        }

        var gate = GetLock(key);

        gate.Wait(cancellationToken);
        try
        {
            if (useCache && TryGetFresh(key, out token))
            {
                return token;
            }

            token = _inner.GetToken(requestContext, cancellationToken);
            _tokens[key] = token;
            return token;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public override async ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken)
    {
        var key = CreateKey(requestContext);
        var useCache = string.IsNullOrEmpty(requestContext.Claims);
        AccessToken token;
        if (useCache && TryGetFresh(key, out token))
        {
            return token;
        }

        var gate = GetLock(key);

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (useCache && TryGetFresh(key, out token))
            {
                return token;
            }

            token = await _inner.GetTokenAsync(requestContext, cancellationToken).ConfigureAwait(false);
            _tokens[key] = token;
            return token;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public void Invalidate(TokenRequestContext requestContext) => _tokens.TryRemove(CreateKey(requestContext), out _);

    private static string CreateKey(TokenRequestContext requestContext)
        => $"{string.Join(' ', requestContext.Scopes)}|{requestContext.Claims ?? string.Empty}|{requestContext.TenantId ?? string.Empty}|{requestContext.IsCaeEnabled}";

    private SemaphoreSlim GetLock(string key) => _locks.GetOrAdd(key, static _ => new SemaphoreSlim(1, 1));

    private bool TryGetFresh(string key, out AccessToken token)
        => _tokens.TryGetValue(key, out token)
            && DateTimeOffset.UtcNow < (token.RefreshOn ?? token.ExpiresOn - RefreshMargin);
}
