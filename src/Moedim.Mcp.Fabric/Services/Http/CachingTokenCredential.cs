using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Azure.Core;

namespace Moedim.Mcp.Fabric.Services.Http;

/// <summary>
/// Thread-safe decorator that caches access tokens per scopes, claims, tenant and CAE flag.
/// A request that carries claims (a claims challenge) always fetches a fresh token.
/// At most 1024 keys are retained; expired entries are evicted first, then the oldest.
/// Some Azure.Identity credentials (Azure CLI, Azure Developer CLI, Azure PowerShell) do not cache tokens themselves.
/// </summary>
public sealed class CachingTokenCredential : TokenCredential, ITokenCacheInvalidator
{
    private const int MaxKeys = 1024;
    private static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(5);

    private readonly TokenCredential _inner;
    private readonly TimeProvider _timeProvider;

    // One entry, with its own lock, per key, so a slow fetch for one audience does not block the others.
    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Lock _evictionSync = new();
    private long _sequence;

    /// <summary>
    /// Initializes a new instance of the <see cref="CachingTokenCredential"/> class.
    /// </summary>
    /// <param name="inner">The credential that issues tokens</param>
    /// <param name="timeProvider">The clock that decides token freshness; the system clock when null</param>
    public CachingTokenCredential(TokenCredential inner, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(inner);

        _inner = inner;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Gets the number of retained keys, each with its lock.
    /// </summary>
    internal int KeyCount => _entries.Count;

    /// <summary>
    /// Gets the number of retained tokens.
    /// </summary>
    internal int TokenCount => _entries.Values.Count(entry => entry.Token is not null);

    /// <inheritdoc />
    public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
    {
        var entry = GetEntry(CreateKey(requestContext));
        var useCache = string.IsNullOrEmpty(requestContext.Claims);
        AccessToken token;
        if (useCache && TryGetFresh(entry, out token))
        {
            return token;
        }

        entry.Gate.Wait(cancellationToken);
        try
        {
            if (useCache && TryGetFresh(entry, out token))
            {
                return token;
            }

            token = _inner.GetToken(requestContext, cancellationToken);
            Store(entry, token);
            return token;
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    /// <inheritdoc />
    public override async ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken)
    {
        var entry = GetEntry(CreateKey(requestContext));
        var useCache = string.IsNullOrEmpty(requestContext.Claims);
        AccessToken token;
        if (useCache && TryGetFresh(entry, out token))
        {
            return token;
        }

        await entry.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (useCache && TryGetFresh(entry, out token))
            {
                return token;
            }

            token = await _inner.GetTokenAsync(requestContext, cancellationToken).ConfigureAwait(false);
            Store(entry, token);
            return token;
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    /// <inheritdoc />
    public void Invalidate(TokenRequestContext requestContext)
    {
        if (_entries.TryGetValue(CreateKey(requestContext), out var entry))
        {
            entry.Token = null;
        }
    }

    private static string CreateKey(TokenRequestContext requestContext)
        => $"{string.Join(' ', requestContext.Scopes)}|{requestContext.Claims ?? string.Empty}|{requestContext.TenantId ?? string.Empty}|{requestContext.IsCaeEnabled}";

    private Entry GetEntry(string key)
    {
        if (_entries.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var created = new Entry { Order = Interlocked.Increment(ref _sequence) };
        var entry = _entries.GetOrAdd(key, created);
        if (ReferenceEquals(entry, created) && _entries.Count > MaxKeys)
        {
            Evict(key);
        }

        return entry;
    }

    // Removing an entry that is in use is harmless: its caller still gets its token, which is just not cached.
    private void Evict(string addedKey)
    {
        lock (_evictionSync)
        {
            var now = _timeProvider.GetUtcNow();
            foreach (var (key, entry) in _entries)
            {
                // Expired, or idle without a token (invalidated or failed fetch).
                var stale = entry.Token is { } cached ? cached.Value.ExpiresOn <= now : entry.Gate.CurrentCount == 1;
                if (stale && key != addedKey)
                {
                    _entries.TryRemove(key, out _);
                }
            }

            var excess = _entries.Count - MaxKeys;
            if (excess <= 0)
            {
                return;
            }

            var oldest = _entries
                .Where(pair => pair.Key != addedKey)
                .OrderBy(pair => pair.Value.Order)
                .Take(excess)
                .Select(pair => pair.Key)
                .ToList();
            foreach (var key in oldest)
            {
                _entries.TryRemove(key, out _);
            }
        }
    }

    private void Store(Entry entry, AccessToken token)
    {
        entry.Token = new StrongBox<AccessToken>(token);
        entry.Order = Interlocked.Increment(ref _sequence);
    }

    private bool TryGetFresh(Entry entry, out AccessToken token)
    {
        token = default;
        var cached = entry.Token;
        if (cached is null)
        {
            return false;
        }

        var now = _timeProvider.GetUtcNow();
        if (cached.Value.ExpiresOn <= now)
        {
            entry.Token = null;
            return false;
        }

        token = cached.Value;
        return now < (token.RefreshOn ?? token.ExpiresOn - RefreshMargin);
    }

    private sealed class Entry
    {
        // Boxed so that readers outside the gate never see a partly written token.
        private volatile StrongBox<AccessToken>? _token;
        private long _order;

        public SemaphoreSlim Gate { get; } = new(1, 1);

        public StrongBox<AccessToken>? Token
        {
            get => _token;
            set => _token = value;
        }

        public long Order
        {
            get => Interlocked.Read(ref _order);
            set => Interlocked.Exchange(ref _order, value);
        }
    }
}
