using AwesomeAssertions;
using Azure.Core;
using Moedim.Mcp.Fabric.Services.Http;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

public class FabricAuthHandlerTests
{
    private static TokenRequestContext Context(string scope = "scope-a") => new([scope]);

    [Fact]
    public async Task SendAsync_WithCredential_SetsBearerHeaderForConfiguredScope()
    {
        var credential = new FakeTokenCredential();
        var stub = new StubHttpMessageHandler(TestData.Json("{}"));
        using var invoker = new HttpMessageInvoker(new FabricAuthHandler(credential, "my-scope") { InnerHandler = stub });
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://example.test/x");

        await invoker.SendAsync(request, TestContext.Current.CancellationToken);

        stub.Requests[0].Authorization.Should().Be("Bearer token-1");
        credential.Scopes.Should().Equal("my-scope");
    }

    [Fact]
    public async Task GetTokenAsync_SecondCallWhileFresh_UsesCache()
    {
        var inner = new FakeTokenCredential(() => DateTimeOffset.UtcNow.AddMinutes(10));
        var cache = new CachingTokenCredential(inner);

        var first = await cache.GetTokenAsync(Context(), TestContext.Current.CancellationToken);
        var second = await cache.GetTokenAsync(Context(), TestContext.Current.CancellationToken);

        second.Token.Should().Be(first.Token);
        inner.Calls.Should().Be(1);
    }

    [Fact]
    public async Task GetTokenAsync_InsideFiveMinuteMargin_Refreshes()
    {
        var inner = new FakeTokenCredential(() => DateTimeOffset.UtcNow.AddMinutes(4));
        var cache = new CachingTokenCredential(inner);

        await cache.GetTokenAsync(Context(), TestContext.Current.CancellationToken);
        var second = await cache.GetTokenAsync(Context(), TestContext.Current.CancellationToken);

        second.Token.Should().Be("token-2");
    }

    [Fact]
    public async Task GetTokenAsync_AfterRefreshOn_Refreshes()
    {
        var inner = new FakeTokenCredential(refreshOn: DateTimeOffset.UtcNow.AddMinutes(-1));
        var cache = new CachingTokenCredential(inner);

        await cache.GetTokenAsync(Context(), TestContext.Current.CancellationToken);
        await cache.GetTokenAsync(Context(), TestContext.Current.CancellationToken);

        inner.Calls.Should().Be(2);
    }

    [Fact]
    public async Task GetTokenAsync_WithDifferentScopes_CachesSeparately()
    {
        var inner = new FakeTokenCredential();
        var cache = new CachingTokenCredential(inner);

        var a = await cache.GetTokenAsync(Context("a"), TestContext.Current.CancellationToken);
        var b = await cache.GetTokenAsync(Context("b"), TestContext.Current.CancellationToken);
        var again = await cache.GetTokenAsync(Context("a"), TestContext.Current.CancellationToken);

        b.Token.Should().NotBe(a.Token);
        again.Token.Should().Be(a.Token);
        inner.Calls.Should().Be(2);
    }

    [Fact]
    public async Task GetTokenAsync_WithConcurrentCallers_FetchesOnce()
    {
        var gate = new TaskCompletionSource();
        var inner = new FakeTokenCredential(gate: gate.Task);
        var cache = new CachingTokenCredential(inner);

        var callers = Enumerable.Range(0, 8)
            .Select(_ => cache.GetTokenAsync(Context(), TestContext.Current.CancellationToken).AsTask())
            .ToList();
        gate.SetResult();
        var tokens = await Task.WhenAll(callers);

        inner.Calls.Should().Be(1);
        tokens.Select(t => t.Token).Distinct().Should().Equal("token-1");
    }

    [Fact]
    public void GetToken_SecondCall_UsesCache()
    {
        var inner = new FakeTokenCredential();
        var cache = new CachingTokenCredential(inner);

        cache.GetToken(Context(), TestContext.Current.CancellationToken);
        cache.GetToken(Context(), TestContext.Current.CancellationToken);

        inner.Calls.Should().Be(1);
    }
}
