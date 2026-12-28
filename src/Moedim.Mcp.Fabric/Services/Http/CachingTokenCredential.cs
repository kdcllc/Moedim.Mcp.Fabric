using System.Collections.Concurrent;
using Azure.Core;

namespace Moedim.Mcp.Fabric.Services.Http;

/// <summary>
/// Thread-safe decorator that caches access tokens per scope set.
/// Some Azure.Identity credentials (Azure CLI, Azure Developer CLI, Azure PowerShell) do not cache tokens themselves.
/// </summary>
public sealed class CachingTokenCredential : TokenCredential
{
    private static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(5);

    private readonly TokenCredential _inner;
    private readonly ConcurrentDictionary<string, AccessToken> _tokens = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _lock = new(1, 1);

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
        if (TryGetFresh(key, out var token))
        {
            return token;
        }

        _lock.Wait(cancellationToken);
        try
        {
            if (TryGetFresh(key, out token))
            {
                return token;
            }

            token = _inner.GetToken(requestContext, cancellationToken);
            _tokens[key] = token;
            return token;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public override async ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken)
    {
        var key = CreateKey(requestContext);
        if (TryGetFresh(key, out var token))
        {
            return token;
        }

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (TryGetFresh(key, out token))
            {
                return token;
            }

            token = await _inner.GetTokenAsync(requestContext, cancellationToken).ConfigureAwait(false);
            _tokens[key] = token;
            return token;
        }
        finally
        {
            _lock.Release();
        }
    }

    private static string CreateKey(TokenRequestContext requestContext) => string.Join(' ', requestContext.Scopes);

    private bool TryGetFresh(string key, out AccessToken token)
        => _tokens.TryGetValue(key, out token)
            && DateTimeOffset.UtcNow < (token.RefreshOn ?? token.ExpiresOn - RefreshMargin);
}
