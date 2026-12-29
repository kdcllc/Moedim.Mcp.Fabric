using System.Net;
using System.Net.Http.Json;
using System.Text;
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

    private static async Task<HttpResponseMessage> SendAsync(
        TokenCredential credential, StubHttpMessageHandler stub, HttpContent? content = null)
    {
        using var invoker = new HttpMessageInvoker(new FabricAuthHandler(credential, "my-scope") { InnerHandler = stub });
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://example.test/x") { Content = content };

        return await invoker.SendAsync(request, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SendAsync_With401ThenOk_ResendsOnceWithNewToken(bool json)
    {
        var inner = new FakeTokenCredential();
        var rejected = TestData.Json("{}", HttpStatusCode.Unauthorized);
        var stub = new StubHttpMessageHandler(rejected, TestData.Json("{}"));
        HttpContent content = json
            ? JsonContent.Create(new { query = "EVALUATE" })
            : new StringContent("{\"query\":\"EVALUATE\"}", Encoding.UTF8, "application/json");

        using var response = await SendAsync(new CachingTokenCredential(inner), stub, content);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        stub.Requests.Select(r => r.Authorization).Should().Equal("Bearer token-1", "Bearer token-2");
        stub.Requests.Select(r => r.Body).Should().AllBe("{\"query\":\"EVALUATE\"}");
        inner.Scopes.Should().Equal("my-scope", "my-scope");
        var readRejected = () => rejected.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        await readRejected.Should().ThrowAsync<ObjectDisposedException>("the rejected response must be disposed");
    }

    [Fact]
    public async Task SendAsync_WithSecond401_ReturnsItWithoutFurtherRetry()
    {
        var second = TestData.Json("{}", HttpStatusCode.Unauthorized);
        var stub = new StubHttpMessageHandler(
            TestData.Json("{}", HttpStatusCode.Unauthorized), second, TestData.Json("{}"));

        using var response = await SendAsync(new CachingTokenCredential(new FakeTokenCredential()), stub);

        response.Should().BeSameAs(second);
        stub.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task SendAsync_With401AndCredentialWithoutInvalidation_DoesNotRetry()
    {
        var credential = new FakeTokenCredential();
        var stub = new StubHttpMessageHandler(TestData.Json("{}", HttpStatusCode.Unauthorized), TestData.Json("{}"));

        using var response = await SendAsync(credential, stub);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        stub.Requests.Should().ContainSingle();
        credential.Calls.Should().Be(1);
    }

    private const string Claims = """{"access_token":{"nbf":{"essential":true,"value":"1700000000"}}}""";

    private static HttpResponseMessage Challenge(string header)
    {
        var response = TestData.Json("{}", HttpStatusCode.Unauthorized);
        response.Headers.TryAddWithoutValidation("WWW-Authenticate", header);
        return response;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SendAsync_With401ClaimsChallenge_RequestsTokenWithDecodedClaims(bool padded)
    {
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(Claims));
        var credential = new ContextRecordingCredential();
        var stub = new StubHttpMessageHandler(
            Challenge($"Bearer error=\"insufficient_claims\", claims=\"{(padded ? encoded : encoded.TrimEnd('='))}\""),
            TestData.Json("{}"));

        using var response = await SendAsync(new CachingTokenCredential(credential), stub);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        credential.Contexts.Select(c => c.Claims).Should().Equal(null, Claims);
        credential.Contexts[1].Scopes.Should().Equal("my-scope");
        stub.Requests.Select(r => r.Authorization).Should().Equal("Bearer token-1", "Bearer token-2");
    }

    [Theory]
    [InlineData("Bearer error=\"invalid_token\"")]
    [InlineData("Bearer error=\"insufficient_claims\", claims=\"not base64!\"")]
    [InlineData("Bearer claims=\"\"")]
    public async Task SendAsync_With401WithoutUsableClaims_ResendsWithoutClaims(string header)
    {
        var credential = new ContextRecordingCredential();
        var stub = new StubHttpMessageHandler(Challenge(header), TestData.Json("{}"));

        using var response = await SendAsync(new CachingTokenCredential(credential), stub);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        credential.Contexts.Select(c => c.Claims).Should().Equal(null, null);
    }

    private sealed class ContextRecordingCredential : TokenCredential
    {
        public List<TokenRequestContext> Contexts { get; } = new();

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
        {
            Contexts.Add(requestContext);
            return new AccessToken($"token-{Contexts.Count}", DateTimeOffset.UtcNow.AddHours(1));
        }

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken)
            => new(GetToken(requestContext, cancellationToken));
    }

    [Fact]
    public async Task SendAsync_With403_DoesNotRetry()
    {
        var inner = new FakeTokenCredential();
        var stub = new StubHttpMessageHandler(TestData.Json("{}", HttpStatusCode.Forbidden), TestData.Json("{}"));

        using var response = await SendAsync(new CachingTokenCredential(inner), stub);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        stub.Requests.Should().ContainSingle();
        inner.Calls.Should().Be(1);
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
