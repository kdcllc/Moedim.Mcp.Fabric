using System.Net;
using System.Security.Cryptography;
using System.Text;
using Azure.Core;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Moedim.Mcp.Fabric.Extensions;
using Moedim.Mcp.Fabric.Services.Http;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

public sealed class HostAllowlistTests : IDisposable
{
    private const string TenantId = "11111111-1111-1111-1111-111111111111";
    private const string ClientId = "22222222-2222-2222-2222-222222222222";
    private const string Authority = $"https://login.microsoftonline.com/{TenantId}/v2.0";
    private const string ToolsList = """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""";

    private static readonly (string Key, string Value)[] PublicBind =
    [
        ("Authentication:Enabled", "true"),
        ("Http:BindAddress", "0.0.0.0"),
        ("Http:AllowedHosts:0", "mcp.example.com")
    ];

    private readonly RSA _rsa = RSA.Create(2048);

    public void Dispose() => _rsa.Dispose();

    [Theory]
    [InlineData("localhost:5000")]
    [InlineData("LOCALHOST")]
    [InlineData("127.0.0.1:5000")]
    [InlineData("[::1]:5000")]
    public async Task Mcp_WithLoopbackBindAndLoopbackHost_IsAccepted(string host)
    {
        await using var app = await StartAsync();

        using var response = await PostAsync(app, token: null, ("Host", host));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("evil.example")]
    [InlineData("localhost.evil.example:5000")]
    [InlineData("mcp.example.com")]
    public async Task Mcp_WithLoopbackBindAndOtherHost_Returns400(string host)
    {
        // Neither the template's AllowedHosts nor Http:AllowedHosts widens a loopback bind.
        await using var app = await StartAsync(("AllowedHosts", "*"), ("Http:AllowedHosts:0", "mcp.example.com"));

        using var response = await PostAsync(app, token: null, ("Host", host));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().BeEmpty();
    }

    [Fact]
    public async Task Mcp_WithPublicBindAndAllowedHost_IsAccepted()
    {
        await using var app = await StartAsync(PublicBind);

        using var response = await PostAsync(app, Token(), ("Host", "mcp.example.com:8443"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("evil.example")]
    [InlineData("localhost")]
    public async Task Mcp_WithPublicBindAndOtherHost_Returns400(string host)
    {
        await using var app = await StartAsync(PublicBind);

        using var response = await PostAsync(app, Token(), ("Host", host));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Health_WithUnlistedHost_Returns200(bool publicBind)
    {
        await using var app = await StartAsync(publicBind ? PublicBind : []);
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Host = "10.1.2.3";

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("evil.example", "localhost", HttpStatusCode.BadRequest)]
    [InlineData("localhost", "public.example.com", HttpStatusCode.OK)]
    public async Task Mcp_WithTrustedForwardedHeaders_FiltersTheReceivedHost(
        string host,
        string forwardedHost,
        HttpStatusCode expected)
    {
        await using var app = await StartAsync(("Http:TrustForwardedHeaders", "true"));

        using var response = await PostAsync(app, token: null, ("Host", host), ("X-Forwarded-Host", forwardedHost));

        response.StatusCode.Should().Be(expected);
    }

    [Theory]
    [InlineData("https://app.example", HttpStatusCode.OK)]
    [InlineData("https://other.example", HttpStatusCode.Forbidden)]
    public async Task Mcp_WithOriginHeader_HonoursConfiguredOrigins(string origin, HttpStatusCode expected)
    {
        await using var app = await StartAsync(("Http:AllowedOrigins:0", "https://app.example/"));

        using var response = await PostAsync(app, token: null, ("Origin", origin));

        response.StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task Start_WithAuthEnabledAndMissingSettings_ReportsEachMessageOnce()
    {
        // A non-loopback bind, as in the container: the HTTP options validator then reads the authentication options.
        Task start() => StartAsync(
            [.. PublicBind, ("Authentication:TenantId", ""), ("Authentication:ClientSecret", "")]);

        var exception = await Record.ExceptionAsync(start);

        // Precondition: the same failures really are raised by two validations.
        exception.Should().BeOfType<AggregateException>()
            .Which.InnerExceptions.Count.Should().BeGreaterThan(1);
        HttpHostExtensions.GetStartupValidationErrors(exception)
            .Should().Contain(message => message.Contains("TenantId"))
            .And.OnlyHaveUniqueItems();
    }

    // Backlog B21
    [Theory]
    [InlineData("evil.example", "mcp.example.com")]
    [InlineData("alt.example.com", "alt.example.com")]
    public async Task Mcp_WithPublicBindAndForwardedHost_AppliesOnlyAllowedHosts(string forwardedHost, string expectedHost)
    {
        await using var app = await StartAsync(
            [.. PublicBind, ("Http:AllowedHosts:1", "alt.example.com"), ("Http:TrustForwardedHeaders", "true")]);

        using var response = await PostAsync(
            app, token: null, ("Host", "mcp.example.com"), ("X-Forwarded-Host", forwardedHost));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.GetValues("WWW-Authenticate").Should().ContainSingle()
            .Which.Should().Contain($"resource_metadata=\"http://{expectedHost}/");
    }

    // Backlog B23
    [Theory]
    [InlineData("http://0.0.0.0:5001", "mcp.example.com", HttpStatusCode.OK)]
    [InlineData("http://0.0.0.0:5001", "localhost", HttpStatusCode.BadRequest)]
    [InlineData("http://*:5001", "evil.example", HttpStatusCode.BadRequest)]
    [InlineData("http://localhost:5001", "localhost", HttpStatusCode.OK)]
    [InlineData("http://localhost:5001", "mcp.example.com", HttpStatusCode.BadRequest)]
    public async Task Mcp_WithKestrelEndpoint_FiltersHostByExposure(string url, string host, HttpStatusCode expected)
    {
        await using var app = await StartAsync(
            ("Authentication:Enabled", "true"),
            ("Kestrel:Endpoints:Public:Url", url),
            ("Http:AllowedHosts:0", "mcp.example.com"));

        using var response = await PostAsync(app, Token(), ("Host", host));

        response.StatusCode.Should().Be(expected);
    }

    // Backlog B23
    [Fact]
    public async Task Start_WithExposedKestrelEndpointAndNoAllowedHosts_Throws()
    {
        var start = () => StartAsync(
            ("Authentication:Enabled", "true"),
            ("Kestrel:Endpoints:Public:Url", "http://0.0.0.0:5001"));

        (await start.Should().ThrowAsync<OptionsValidationException>())
            .Which.Message.Should().Contain("Http:AllowedHosts is required when Kestrel:Endpoints");
    }

    private async Task<WebApplication> StartAsync(params (string Key, string Value)[] settings)
    {
        var values = new Dictionary<string, string?>
        {
            ["Fabric:WorkspaceId"] = "workspace-abc",
            ["Authentication:Enabled"] = "false",
            ["Authentication:TenantId"] = TenantId,
            ["Authentication:ClientId"] = ClientId,
            ["Authentication:ClientSecret"] = "not-a-real-secret",
            ["AzureMonitor:ConnectionString"] = ""
        };
        foreach (var (key, value) in settings)
        {
            values[key] = value;
        }

        var app = HttpHostExtensions.BuildFabricHttpApp([], 5000, disableHttpsRedirect: true, builder =>
        {
            builder.WebHost.UseTestServer();
            builder.Configuration.AddInMemoryCollection(values);
            builder.Services.AddSingleton<IOnBehalfOfClient>(new StubOnBehalfOfClient());
            builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Configuration = new OpenIdConnectConfiguration { Issuer = Authority };
                options.Configuration.SigningKeys.Add(new RsaSecurityKey(_rsa));
                options.ConfigurationManager = null;
            });
        });

        try
        {
            await app.StartAsync(TestContext.Current.CancellationToken);
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }

        return app;
    }

    private string Token() => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = Authority,
        Audience = $"api://{ClientId}",
        Claims = new Dictionary<string, object> { ["sub"] = "user", ["scp"] = "access_as_user" },
        Expires = DateTime.UtcNow.AddHours(1),
        SigningCredentials = new SigningCredentials(new RsaSecurityKey(_rsa), SecurityAlgorithms.RsaSha256)
    });

    private static async Task<HttpResponseMessage> PostAsync(
        WebApplication app,
        string? token,
        params (string Name, string Value)[] headers)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(ToolsList, Encoding.UTF8, "application/json")
        };
        request.Headers.Add("Accept", "application/json, text/event-stream");
        if (token is not null)
        {
            request.Headers.Add("Authorization", $"Bearer {token}");
        }

        foreach (var (name, value) in headers)
        {
            request.Headers.Add(name, value);
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private sealed class StubOnBehalfOfClient : IOnBehalfOfClient
    {
        public Task<AccessToken> AcquireTokenOnBehalfOfAsync(
            string userAssertion,
            IReadOnlyList<string> scopes,
            bool forceRefresh,
            CancellationToken cancellationToken)
            => Task.FromResult(new AccessToken("obo-token", DateTimeOffset.UtcNow.AddHours(1)));
    }
}
