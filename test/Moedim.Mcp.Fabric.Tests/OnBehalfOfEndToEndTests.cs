using System.Net;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Identity.Client;
using Moedim.Mcp.Fabric.Extensions;
using Moedim.Mcp.Fabric.Services.Http;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

/// <summary>
/// HTTP request to Fabric request through the real host, gate middleware, credential and FabricAuthHandler.
/// Only the On-Behalf-Of client and the Fabric HTTP endpoints are fakes.
/// </summary>
public sealed class OnBehalfOfEndToEndTests : IDisposable
{
    private readonly TestJwtIssuer _issuer = new();
    private readonly PerUserOnBehalfOfClient _obo = new();
    private HttpStatusCode _fabricStatus = HttpStatusCode.OK;
    private readonly StubHttpMessageHandler _fabric;

    public OnBehalfOfEndToEndTests()
        => _fabric = new StubHttpMessageHandler(_ => TestData.Json("""{"value":[]}""", _fabricStatus));

    public void Dispose() => _issuer.Dispose();

    [Fact]
    public async Task ListSemanticModels_WithValidToken_SendsUsersPowerBiOnBehalfOfToken()
    {
        await using var app = await StartAsync();

        var isError = await CallToolAsync(app, "list_semantic_models", _issuer.Token("alice"));

        isError.Should().BeFalse();
        _fabric.Requests.Should().ContainSingle()
            .Which.Authorization.Should().Be("Bearer obo-powerbi-token-for-alice");
        _obo.Calls.Should().NotBeEmpty().And.OnlyContain(call => call.Scope == PerUserOnBehalfOfClient.PowerBiScope);
    }

    [Fact]
    public async Task ListWorkspaces_WithValidToken_RequestsFabricAudienceAndSendsThatToken()
    {
        await using var app = await StartAsync();

        var isError = await CallToolAsync(app, "list_workspaces", _issuer.Token("alice"));

        isError.Should().BeFalse();
        _obo.Calls.Should().ContainSingle(call => call.Scope == PerUserOnBehalfOfClient.FabricScope);
        var request = _fabric.Requests.Should().ContainSingle().Subject;
        request.Uri.Host.Should().Be("api.fabric.microsoft.com");
        request.Authorization.Should().Be("Bearer obo-fabric-token-for-alice");
    }

    [Fact]
    public async Task ToolCalls_FromTwoUsers_EachSendTheirOwnToken()
    {
        await using var app = await StartAsync();
        var alice = _issuer.Token("alice");
        var bob = _issuer.Token("bob");

        await CallToolAsync(app, "list_semantic_models", alice);
        await CallToolAsync(app, "list_semantic_models", bob);
        await CallToolAsync(app, "list_semantic_models", alice);

        _fabric.Requests.Select(request => request.Authorization).Should().Equal(
            "Bearer obo-powerbi-token-for-alice",
            "Bearer obo-powerbi-token-for-bob",
            "Bearer obo-powerbi-token-for-alice");
    }

    [Fact]
    public async Task ToolCall_WhenFabricReturns401_ForceRefreshesExactlyOnceAndResends()
    {
        _fabricStatus = HttpStatusCode.Unauthorized;
        await using var app = await StartAsync();

        var isError = await CallToolAsync(app, "list_semantic_models", _issuer.Token("alice"));

        isError.Should().BeTrue();
        _obo.Calls.Should().ContainSingle(call => call.ForceRefresh)
            .Which.Scope.Should().Be(PerUserOnBehalfOfClient.PowerBiScope);
        _fabric.Requests.Select(request => request.Authorization).Should().Equal(
            "Bearer obo-powerbi-token-for-alice",
            "Bearer obo-powerbi-token-for-alice-refreshed");
    }

    [Fact]
    public async Task ListWorkspaces_WhenFabricAudienceExchangeFails_ReturnsToolErrorWithoutOutboundRequest()
    {
        _obo.FailureForScope = scope => scope == PerUserOnBehalfOfClient.FabricScope
            ? new MsalUiRequiredException("invalid_grant", "consent required")
            : null;
        await using var app = await StartAsync();

        var isError = await CallToolAsync(app, "list_workspaces", _issuer.Token("alice"));

        isError.Should().BeTrue();
        _obo.Calls.Should().Contain(call => call.Scope == PerUserOnBehalfOfClient.FabricScope);
        // The gate's own exchange is the only Power BI one: a failed Fabric exchange does not fall back to it.
        _obo.Calls.Where(call => call.Scope == PerUserOnBehalfOfClient.PowerBiScope)
            .Should().ContainSingle().Which.ForceRefresh.Should().BeFalse();
        _fabric.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Mcp_WithTokenSignedByUntrustedKey_Returns401()
    {
        using var attacker = new TestJwtIssuer();
        await using var app = await StartAsync();

        using var response = await PostAsync(app, "list_semantic_models", attacker.Token("alice"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _obo.Calls.Should().BeEmpty();
        _fabric.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Mcp_WithUnsignedToken_Returns401()
    {
        await using var app = await StartAsync();
        var token = TestJwtIssuer.UnsignedToken("alice");
        new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(token).Alg.Should().Be("none");

        using var response = await PostAsync(app, "list_semantic_models", token);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _obo.Calls.Should().BeEmpty();
        _fabric.Requests.Should().BeEmpty();
    }

    private async Task<WebApplication> StartAsync()
    {
        var app = HttpHostExtensions.BuildFabricHttpApp([], 5000, disableHttpsRedirect: true, builder =>
        {
            builder.WebHost.UseTestServer();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Fabric:WorkspaceId"] = "workspace-abc",
                ["Authentication:Enabled"] = "true",
                ["Authentication:TenantId"] = TestJwtIssuer.TenantId,
                ["Authentication:ClientId"] = TestJwtIssuer.ClientId,
                ["Authentication:ClientSecret"] = "not-a-real-secret",
                ["AzureMonitor:ConnectionString"] = ""
            });
            builder.Services.AddSingleton<IOnBehalfOfClient>(_obo);
            builder.Services.AddHttpClient(FabricHttpClientNames.PowerBi).ConfigurePrimaryHttpMessageHandler(() => _fabric);
            builder.Services.AddHttpClient(FabricHttpClientNames.FabricCore).ConfigurePrimaryHttpMessageHandler(() => _fabric);
            builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Configuration = _issuer.CreateConfiguration();
                options.ConfigurationManager = null;
            });
        });

        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private static async Task<HttpResponseMessage> PostAsync(WebApplication app, string tool, string token)
    {
        using var client = app.GetTestClient();
        var body = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id = 1,
            method = "tools/call",
            @params = new { name = tool, arguments = new { } }
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        request.Headers.Add("Accept", "application/json, text/event-stream");
        request.Headers.Add("Authorization", $"Bearer {token}");

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>Calls a tool and returns the isError flag of its result.</summary>
    private static async Task<bool> CallToolAsync(WebApplication app, string tool, string token)
    {
        using var response = await PostAsync(app, tool, token);
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        // The Streamable HTTP transport answers with one server-sent event.
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var data = content.Split('\n').Single(line => line.StartsWith("data:", StringComparison.Ordinal));
        using var document = JsonDocument.Parse(data["data:".Length..]);
        var result = document.RootElement.GetProperty("result");
        return result.TryGetProperty("isError", out var isError) && isError.GetBoolean();
    }
}
