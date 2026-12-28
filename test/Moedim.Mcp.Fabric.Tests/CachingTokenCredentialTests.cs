using AwesomeAssertions;
using Azure.Core;
using Moedim.Mcp.Fabric.Services.Http;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

public class CachingTokenCredentialTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static TokenRequestContext Context(
        string[]? scopes = null, string? claims = null, string? tenantId = null, bool isCaeEnabled = false)
        => new(scopes ?? ["scope-a"], claims: claims, tenantId: tenantId, isCaeEnabled: isCaeEnabled);

    private static ValueTask<AccessToken> GetAsync(CachingTokenCredential cache, TokenRequestContext context)
        => cache.GetTokenAsync(context, TestContext.Current.CancellationToken);

    public static TheoryData<string> KeyComponents => new("scopes", "claims", "tenant", "cae");

    [Theory]
    [MemberData(nameof(KeyComponents))]
    public async Task GetTokenAsync_WithDifferentKeyComponent_CachesSeparately(string component)
    {
        var other = component switch
        {
            "scopes" => Context(scopes: ["scope-a", "scope-b"]),
            "claims" => Context(claims: "{\"access_token\":{}}"),
            "tenant" => Context(tenantId: "tenant-b"),
            _ => Context(isCaeEnabled: true)
        };
        var cache = new CachingTokenCredential(new FakeTokenCredential());

        var first = await GetAsync(cache, Context());
        var different = await GetAsync(cache, other);
        var again = await GetAsync(cache, Context());

        different.Token.Should().Be("token-2");
        again.Token.Should().Be(first.Token);
    }

    [Fact]
    public async Task GetTokenAsync_WithClaims_AlwaysFetchesFresh()
    {
        var inner = new FakeTokenCredential();
        var cache = new CachingTokenCredential(inner);

        await GetAsync(cache, Context(claims: "challenge"));
        var second = await GetAsync(cache, Context(claims: "challenge"));

        second.Token.Should().Be("token-2");
        inner.Calls.Should().Be(2);
    }

    [Fact]
    public void GetToken_WithClaims_AlwaysFetchesFresh()
    {
        var inner = new FakeTokenCredential();
        var cache = new CachingTokenCredential(inner);

        cache.GetToken(Context(claims: "challenge"), TestContext.Current.CancellationToken);
        var second = cache.GetToken(Context(claims: "challenge"), TestContext.Current.CancellationToken);

        second.Token.Should().Be("token-2");
    }

    [Fact]
    public async Task GetTokenAsync_WhileOtherScopeIsFetching_IsNotBlocked()
    {
        var inner = new GatedCredential("slow");
        var cache = new CachingTokenCredential(inner);
        var slow = GetAsync(cache, Context(scopes: ["slow"])).AsTask();

        try
        {
            var fast = await GetAsync(cache, Context(scopes: ["fast"])).AsTask()
                .WaitAsync(Timeout, TestContext.Current.CancellationToken);

            fast.Token.Should().Be("fast");
            slow.IsCompleted.Should().BeFalse();
        }
        finally
        {
            inner.Release();
        }

        (await slow).Token.Should().Be("slow");
    }

    [Fact]
    public async Task GetToken_WhileOtherScopeIsFetching_IsNotBlocked()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var inner = new GatedCredential("slow");
        var cache = new CachingTokenCredential(inner);
        var slow = Task.Run(() => cache.GetToken(Context(scopes: ["slow"]), cancellationToken), cancellationToken);
        await inner.Entered.WaitAsync(Timeout, cancellationToken);

        try
        {
            var fast = await Task.Run(() => cache.GetToken(Context(scopes: ["fast"]), cancellationToken), cancellationToken)
                .WaitAsync(Timeout, cancellationToken);

            fast.Token.Should().Be("fast");
            slow.IsCompleted.Should().BeFalse();
        }
        finally
        {
            inner.Release();
        }

        (await slow).Token.Should().Be("slow");
    }

    [Fact]
    public async Task Invalidate_CachedKey_RemovesOnlyThatEntry()
    {
        var inner = new FakeTokenCredential();
        var cache = new CachingTokenCredential(inner);
        await GetAsync(cache, Context(tenantId: "a"));
        await GetAsync(cache, Context(tenantId: "b"));

        cache.Invalidate(Context(tenantId: "a"));
        var refetched = await GetAsync(cache, Context(tenantId: "a"));
        var kept = cache.GetToken(Context(tenantId: "b"), TestContext.Current.CancellationToken);

        refetched.Token.Should().Be("token-3");
        kept.Token.Should().Be("token-2");
        inner.Calls.Should().Be(3);
    }

    [Theory]
    [InlineData(4, null, 2)] // Inside the five-minute margin.
    [InlineData(6, null, 1)] // Outside the margin.
    [InlineData(4, 1, 1)] // A future RefreshOn replaces the margin.
    [InlineData(60, -1, 2)] // A past RefreshOn refreshes a long-lived token.
    public async Task GetToken_RefreshWindow_AppliesToSyncAndAsyncPaths(int expiresInMinutes, int? refreshInMinutes, int calls)
    {
        DateTimeOffset? refreshOn = refreshInMinutes is { } minutes ? DateTimeOffset.UtcNow.AddMinutes(minutes) : null;
        var syncInner = new FakeTokenCredential(() => DateTimeOffset.UtcNow.AddMinutes(expiresInMinutes), refreshOn);
        var asyncInner = new FakeTokenCredential(() => DateTimeOffset.UtcNow.AddMinutes(expiresInMinutes), refreshOn);
        var syncCache = new CachingTokenCredential(syncInner);
        var asyncCache = new CachingTokenCredential(asyncInner);

        syncCache.GetToken(Context(), TestContext.Current.CancellationToken);
        syncCache.GetToken(Context(), TestContext.Current.CancellationToken);
        await GetAsync(asyncCache, Context());
        await GetAsync(asyncCache, Context());

        syncInner.Calls.Should().Be(calls);
        asyncInner.Calls.Should().Be(calls);
    }

    [Fact]
    public async Task GetTokenAsync_WithInjectedClock_RefreshesWhenItAdvances()
    {
        var time = new ManualTimeProvider();
        var inner = new FakeTokenCredential(() => time.GetUtcNow().AddHours(1));
        var cache = new CachingTokenCredential(inner, time);

        await GetAsync(cache, Context());
        time.Advance(TimeSpan.FromMinutes(56));
        var second = await GetAsync(cache, Context());

        second.Token.Should().Be("token-2");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetToken_WithExpiredTokenAndFailingRefresh_RemovesIt(bool async)
    {
        var time = new ManualTimeProvider();
        var fail = false;
        var inner = new FakeTokenCredential(
            () => fail ? throw new InvalidOperationException("unavailable") : time.GetUtcNow().AddHours(1));
        var cache = new CachingTokenCredential(inner, time);
        await GetAsync(cache, Context());
        time.Advance(TimeSpan.FromHours(2));
        fail = true;

        var action = async () => _ = async
            ? await GetAsync(cache, Context())
            : cache.GetToken(Context(), TestContext.Current.CancellationToken);

        await action.Should().ThrowAsync<InvalidOperationException>();
        cache.TokenCount.Should().Be(0);
    }

    [Fact]
    public async Task GetTokenAsync_BeyondKeyCap_EvictsTheOldest()
    {
        var inner = new FakeTokenCredential();
        var cache = new CachingTokenCredential(inner);
        for (var key = 0; key <= 1024; key++)
        {
            await GetAsync(cache, Context(scopes: [$"scope-{key}"]));
        }

        cache.KeyCount.Should().Be(1024);
        await GetAsync(cache, Context(scopes: ["scope-1024"]));
        await GetAsync(cache, Context(scopes: ["scope-1"]));
        inner.Calls.Should().Be(1025);
        await GetAsync(cache, Context(scopes: ["scope-0"]));
        inner.Calls.Should().Be(1026);
    }

    [Fact]
    public async Task GetTokenAsync_BeyondKeyCapWithExpiredEntry_EvictsItBeforeOlderLiveOnes()
    {
        var time = new ManualTimeProvider();
        var lifetime = TimeSpan.FromHours(8);
        var inner = new FakeTokenCredential(() => time.GetUtcNow() + lifetime);
        var cache = new CachingTokenCredential(inner, time);
        await GetAsync(cache, Context(scopes: ["oldest"]));
        lifetime = TimeSpan.FromHours(1);
        await GetAsync(cache, Context(scopes: ["short-lived"]));
        lifetime = TimeSpan.FromHours(8);
        for (var key = 0; key < 1022; key++)
        {
            await GetAsync(cache, Context(scopes: [$"scope-{key}"]));
        }

        time.Advance(TimeSpan.FromHours(2));
        await GetAsync(cache, Context(scopes: ["overflow"]));
        await GetAsync(cache, Context(scopes: ["oldest"]));

        cache.KeyCount.Should().Be(1024);
        inner.Calls.Should().Be(1025);
    }

    [Fact]
    public async Task GetTokenAsync_WithManyFailingKeys_StaysWithinKeyCap()
    {
        var inner = new FakeTokenCredential(() => throw new InvalidOperationException("unavailable"));
        var cache = new CachingTokenCredential(inner);

        for (var key = 0; key < 1100; key++)
        {
            var action = async () => await GetAsync(cache, Context(scopes: [$"scope-{key}"]));
            await action.Should().ThrowAsync<InvalidOperationException>();
        }

        cache.KeyCount.Should().BeLessThanOrEqualTo(1024);
    }

    /// <summary>Returns the scope as the token and holds the fetch of one scope until released.</summary>
    private sealed class GatedCredential(string gatedScope) : TokenCredential
    {
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Entered => _entered.Task;

        public void Release() => _gate.TrySetResult();

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
            => GetTokenAsync(requestContext, cancellationToken).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken)
        {
            var scope = requestContext.Scopes[0];
            if (scope == gatedScope)
            {
                _entered.TrySetResult();
                await _gate.Task.ConfigureAwait(false);
            }

            return new AccessToken(scope, DateTimeOffset.UtcNow.AddHours(1));
        }
    }
}

/// <summary>A clock that moves only when told to.</summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
