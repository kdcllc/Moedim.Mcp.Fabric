using System.Security.Claims;
using AwesomeAssertions;
using Azure.Core;
using Azure.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moedim.Mcp.Fabric.Configuration;
using Moedim.Mcp.Fabric.Extensions;
using Moedim.Mcp.Fabric.Services.Http;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

public class OnBehalfOfTokenCredentialTests
{
    private const string PowerBiScope = "https://analysis.windows.net/powerbi/api/.default";
    private const string FabricScope = "https://api.fabric.microsoft.com/.default";

    private static readonly TokenRequestContext PowerBi = new([PowerBiScope]);
    private static readonly TokenRequestContext Fabric = new([FabricScope]);

    private readonly FakeOnBehalfOfClient _client = new();
    private readonly FakeAccessor _accessor = new() { Assertion = "user-a" };

    private OnBehalfOfTokenCredential CreateCredential() => new(_client, _accessor);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task GetTokenAsync_WithoutAssertion_ThrowsAndNeverCallsClient(string? assertion)
    {
        _accessor.Assertion = assertion;
        var credential = CreateCredential();

        var action = async () => await credential.GetTokenAsync(PowerBi, TestContext.Current.CancellationToken);

        (await action.Should().ThrowAsync<AuthenticationFailedException>())
            .WithMessage("No authenticated user token is available for the On-Behalf-Of exchange.");
        _client.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task GetTokenAsync_WithPowerBiAndFabricScopes_ForwardsThemAsGiven()
    {
        var credential = CreateCredential();

        var powerBi = await credential.GetTokenAsync(PowerBi, TestContext.Current.CancellationToken);
        await credential.GetTokenAsync(Fabric, TestContext.Current.CancellationToken);

        powerBi.Token.Should().Be("obo-user-a");
        _client.Calls.Should().Equal(("user-a", PowerBiScope, false), ("user-a", FabricScope, false));
    }

    [Fact]
    public void GetToken_Synchronous_ReturnsExchangedToken()
    {
        var credential = CreateCredential();

        var token = credential.GetToken(PowerBi, TestContext.Current.CancellationToken);

        token.Token.Should().Be("obo-user-a");
    }

    [Fact]
    public async Task Invalidate_ForOneScope_ForcesExactlyOneRefreshOfThatScopeOnly()
    {
        var credential = CreateCredential();

        credential.Invalidate(PowerBi);
        await credential.GetTokenAsync(Fabric, TestContext.Current.CancellationToken);
        await credential.GetTokenAsync(PowerBi, TestContext.Current.CancellationToken);
        await credential.GetTokenAsync(PowerBi, TestContext.Current.CancellationToken);

        _client.Calls.Select(call => call.ForceRefresh).Should().Equal(false, true, false);
    }

    [Fact]
    public async Task Invalidate_ForOneUser_DoesNotForceAnotherUser()
    {
        var credential = CreateCredential();

        credential.Invalidate(PowerBi);
        _accessor.Assertion = "user-b";
        await credential.GetTokenAsync(PowerBi, TestContext.Current.CancellationToken);

        _client.Calls.Should().ContainSingle().Which.ForceRefresh.Should().BeFalse();
    }

    [Fact]
    public async Task GetTokenAsync_WhenForcedExchangeFails_ForcesTheNextAttempt()
    {
        var credential = CreateCredential();
        credential.Invalidate(PowerBi);
        _client.Failure = new InvalidOperationException("exchange failed");

        var action = async () => await credential.GetTokenAsync(PowerBi, TestContext.Current.CancellationToken);
        await action.Should().ThrowAsync<InvalidOperationException>();
        _client.Failure = null;
        await credential.GetTokenAsync(PowerBi, TestContext.Current.CancellationToken);

        _client.Calls.Select(call => call.ForceRefresh).Should().Equal(true, true);
    }

    [Theory]
    [InlineData(9, true)]
    [InlineData(10, false)]
    public async Task GetTokenAsync_AfterInvalidation_ForcesRefreshOnlyWithinTenMinutes(int minutesLater, bool forced)
    {
        var time = new ManualTimeProvider();
        var credential = new OnBehalfOfTokenCredential(_client, _accessor, time);

        credential.Invalidate(PowerBi);
        time.Advance(TimeSpan.FromMinutes(minutesLater));
        await credential.GetTokenAsync(PowerBi, TestContext.Current.CancellationToken);

        _client.Calls.Should().ContainSingle().Which.ForceRefresh.Should().Be(forced);
    }

    [Fact]
    public void Invalidate_AfterEarlierFlagsExpired_DropsThem()
    {
        var time = new ManualTimeProvider();
        var credential = new OnBehalfOfTokenCredential(_client, _accessor, time);
        credential.Invalidate(PowerBi);
        time.Advance(TimeSpan.FromMinutes(11));

        credential.Invalidate(Fabric);

        credential.InvalidationCount.Should().Be(1);
    }

    [Fact]
    public async Task Invalidate_BeyondTenThousandFlags_EvictsTheOldest()
    {
        var credential = new OnBehalfOfTokenCredential(_client, _accessor, new ManualTimeProvider());
        for (var user = 0; user <= 10_000; user++)
        {
            _accessor.Assertion = $"user-{user}";
            credential.Invalidate(PowerBi);
        }

        credential.InvalidationCount.Should().Be(10_000);
        _accessor.Assertion = "user-0";
        await credential.GetTokenAsync(PowerBi, TestContext.Current.CancellationToken);
        _accessor.Assertion = "user-1";
        await credential.GetTokenAsync(PowerBi, TestContext.Current.CancellationToken);

        _client.Calls.Select(call => call.ForceRefresh).Should().Equal(false, true);
    }

    [Fact]
    public async Task GetTokenAsync_WithTwoUsers_PassesEachAssertionIndependently()
    {
        var credential = CreateCredential();

        var first = await credential.GetTokenAsync(PowerBi, TestContext.Current.CancellationToken);
        _accessor.Assertion = "user-b";
        var second = await credential.GetTokenAsync(PowerBi, TestContext.Current.CancellationToken);

        first.Token.Should().Be("obo-user-a");
        second.Token.Should().Be("obo-user-b");
        _client.Calls.Select(call => call.Assertion).Should().Equal("user-a", "user-b");
    }

    [Theory]
    [InlineData(false, false, typeof(CachingTokenCredential))]
    [InlineData(true, false, typeof(OnBehalfOfTokenCredential))]
    [InlineData(true, true, typeof(OnBehalfOfTokenCredential))]
    public void AddFabricOnBehalfOf_InAnyOrder_SelectsOutboundCredential(bool onBehalfOf, bool onBehalfOfFirst, Type expected)
    {
        var configuration = Configuration();
        var services = new ServiceCollection();
        if (onBehalfOf && onBehalfOfFirst)
        {
            services.AddFabricOnBehalfOf(configuration);
        }

        services.AddFabricSemanticModel(configuration);
        if (onBehalfOf && !onBehalfOfFirst)
        {
            services.AddFabricOnBehalfOf(configuration);
        }

        using var provider = services.BuildServiceProvider();

        provider.GetRequiredKeyedService<TokenCredential>(FabricHttpClientNames.OutboundCredentialKey)
            .Should().BeOfType(expected);
    }

    [Fact]
    public void AddFabricOnBehalfOf_WithoutClientCredential_FailsValidation()
    {
        var services = new ServiceCollection();
        services.AddFabricOnBehalfOf(Configuration(secret: null));
        using var provider = services.BuildServiceProvider();

        var action = () => provider.GetRequiredService<IOptions<FabricAuthOptions>>().Value;

        action.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void GetTokenCacheLimits_FromOptions_ReturnsSizeInBytesAndExpiration()
    {
        var options = new FabricAuthOptions { TokenCacheSizeLimitMb = 7, TokenCacheExpirationMinutes = 13 };

        var (sizeLimit, expiration) = MsalOnBehalfOfClient.GetTokenCacheLimits(options);

        sizeLimit.Should().Be(7 * 1024L * 1024L);
        expiration.Should().Be(TimeSpan.FromMinutes(13));
    }

    [Theory]
    [InlineData(false, "Bearer incoming-token", null)]
    [InlineData(true, "Bearer incoming-token", "incoming-token")]
    [InlineData(true, "Basic abc", null)]
    [InlineData(true, "Bearer ", null)]
    public void GetUserAssertion_ByPrincipalAndHeader_ReturnsTokenOnlyWhenAuthenticated(
        bool authenticated,
        string header,
        string? expected)
    {
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(authenticated ? "Bearer" : null))
        };
        context.Request.Headers.Authorization = header;
        var accessor = new HttpContextUserAssertionAccessor(new HttpContextAccessor { HttpContext = context });

        accessor.GetUserAssertion().Should().Be(expected);
    }

    private static IConfiguration Configuration(string? secret = "placeholder-not-a-secret")
        => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Fabric:WorkspaceId"] = "workspace-1",
                ["Authentication:Enabled"] = "true",
                ["Authentication:TenantId"] = "11111111-1111-1111-1111-111111111111",
                ["Authentication:ClientId"] = "22222222-2222-2222-2222-222222222222",
                ["Authentication:ClientSecret"] = secret
            })
            .Build();

    private sealed class FakeAccessor : IUserAssertionAccessor
    {
        public string? Assertion { get; set; }

        public string? GetUserAssertion() => Assertion;
    }

    private sealed class FakeOnBehalfOfClient : IOnBehalfOfClient
    {
        public List<(string Assertion, string Scopes, bool ForceRefresh)> Calls { get; } = new();

        public Exception? Failure { get; set; }

        public Task<AccessToken> AcquireTokenOnBehalfOfAsync(
            string userAssertion,
            IReadOnlyList<string> scopes,
            bool forceRefresh,
            CancellationToken cancellationToken)
        {
            Calls.Add((userAssertion, string.Join(' ', scopes), forceRefresh));
            return Failure is null
                ? Task.FromResult(new AccessToken($"obo-{userAssertion}", DateTimeOffset.UtcNow.AddHours(1)))
                : Task.FromException<AccessToken>(Failure);
        }
    }
}
