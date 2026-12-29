using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Azure.Core;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Client;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.AspNetCore;
using Moedim.Mcp.Fabric.Extensions;
using Moedim.Mcp.Fabric.Services.Http;
using Xunit;
using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace Moedim.Mcp.Fabric.Tests;

public sealed class HttpHostAuthTests : IDisposable
{
    private const string TenantId = "11111111-1111-1111-1111-111111111111";
    private const string ClientId = "22222222-2222-2222-2222-222222222222";
    private const string Audience = $"api://{ClientId}";
    private const string Authority = $"https://login.microsoftonline.com/{TenantId}/v2.0";
    private const string MetadataPath = "/.well-known/oauth-protected-resource/mcp";
    private const string ToolsList = """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""";
    private const string Initialize =
        """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""";
    private const string ListDatasets =
        """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"list_semantic_models","arguments":{}}}""";

    private readonly RSA _rsa = RSA.Create(2048);
    private readonly FakeOnBehalfOfClient _obo = new();
    private readonly StubHttpMessageHandler _fabric = new(_ => TestData.Json("""{"value":[]}"""));

    private const string RemoteIpHeader = "X-Test-Remote-Ip";

    private readonly CapturingLoggerProvider _logs = new();

    // The issuer of the signing metadata is accepted besides the configured issuers.
    private string _metadataIssuer = Authority;

    public void Dispose() => _rsa.Dispose();

    [Fact]
    public async Task Mcp_WithoutToken_Returns401WithResourceMetadata()
    {
        await using var app = await StartAsync();

        using var response = await PostAsync(app, ToolsList, token: null);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Challenge(response).Should().Contain("resource_metadata=").And.Contain(MetadataPath);
        _obo.Calls.Should().Be(0);
    }

    [Theory]
    [InlineData("https://login.microsoftonline.com/33333333-3333-3333-3333-333333333333/v2.0")]
    [InlineData("https://sts.windows.net/33333333-3333-3333-3333-333333333333/")]
    public async Task Mcp_WithOtherTenantIssuer_Returns401(string issuer)
    {
        await using var app = await StartAsync();

        using var response = await PostAsync(app, ToolsList, Token(issuer: issuer));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _obo.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Mcp_WithWrongAudience_Returns401()
    {
        await using var app = await StartAsync();

        using var response = await PostAsync(app, ToolsList, Token(audience: "api://someone-else"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _obo.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Mcp_WithExpiredToken_Returns401()
    {
        await using var app = await StartAsync();

        using var response = await PostAsync(app, ToolsList, Token(expires: DateTime.UtcNow.AddHours(-1)));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _obo.Calls.Should().Be(0);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("access_as_user_readonly other")]
    public async Task Mcp_WithoutRequiredScope_Returns403(string? scope)
    {
        await using var app = await StartAsync();

        using var response = await PostAsync(app, ToolsList, Token(scope: scope));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _obo.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Mcp_WhenOnBehalfOfFails_Returns401AndNeverCallsFabric()
    {
        var failure = new MsalUiRequiredException("invalid_grant", "consent required");
        typeof(MsalServiceException).GetProperty(nameof(MsalServiceException.Claims))!.SetValue(failure, """{"a":1}""");
        _obo.Failure = failure;
        await using var app = await StartAsync();
        var token = Token();

        using var response = await PostAsync(app, ListDatasets, token);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Challenge(response).Should()
            .StartWith("Bearer error=\"invalid_token\", error_description=\"On-Behalf-Of exchange failed\"")
            .And.Contain($"resource_metadata=\"http://localhost{MetadataPath}\"")
            .And.Contain($"claims=\"{Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"a":1}"""))}\"")
            .And.NotContain(token);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Be("Unauthorized");
        _fabric.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Mcp_WhenCredentialFails_Returns401()
    {
        _obo.Failure = new Azure.Identity.CredentialUnavailableException("no managed identity");
        await using var app = await StartAsync();

        using var response = await PostAsync(app, ListDatasets, Token());

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Challenge(response).Should().Contain(MetadataPath).And.NotContain("claims=");
        _fabric.Requests.Should().BeEmpty();
    }

    public static TheoryData<Exception> UnavailableFailures => new()
    {
        new HttpRequestException("connection refused"),
        new MsalServiceException("service_not_available", "down", 503),
        new MsalClientException(MsalError.RequestTimeout, "timed out")
    };

    [Theory]
    [MemberData(nameof(UnavailableFailures), DisableDiscoveryEnumeration = true)]
    public async Task Mcp_WhenIdentityProviderUnreachable_Returns503AndNeverCallsFabric(Exception failure)
    {
        _obo.Failure = failure;
        await using var app = await StartAsync();

        using var response = await PostAsync(app, ListDatasets, Token());

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        response.Headers.RetryAfter!.Delta.Should().Be(TimeSpan.FromSeconds(5));
        response.Headers.Contains("WWW-Authenticate").Should().BeFalse();
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Be("Service Unavailable");
        _fabric.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData(Audience, Authority)]
    [InlineData(ClientId, $"https://sts.windows.net/{TenantId}/")]
    public async Task Mcp_WithValidToken_ListsTools(string audience, string issuer)
    {
        await using var app = await StartAsync();
        var token = Token(issuer: issuer, audience: audience);

        using var response = await PostAsync(app, ToolsList, token);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
            .Should().Contain("list_semantic_models");
        _obo.Assertions.Should().Equal(token);
        _obo.Scopes.Should().Equal("https://analysis.windows.net/powerbi/api/.default");
    }

    [Fact]
    public async Task ToolCall_WithValidToken_CallsFabricWithOnBehalfOfToken()
    {
        await using var app = await StartAsync();

        using var response = await PostAsync(app, ListDatasets, Token());

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        _fabric.Requests.Should().ContainSingle().Which.Authorization.Should().Be("Bearer obo-token");
    }

    [Fact]
    public async Task ResourceMetadata_WithAuthEnabled_ListsAuthorityScopeAndResource()
    {
        await using var app = await StartAsync(("Http:PublicBaseUrl", "http://localhost/"));
        using var client = app.GetTestClient();

        var json = await client.GetStringAsync(MetadataPath, TestContext.Current.CancellationToken);

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        root.GetProperty("authorization_servers").EnumerateArray().Select(e => e.GetString()).Should().Equal(Authority);
        root.GetProperty("scopes_supported").EnumerateArray().Select(e => e.GetString())
            .Should().Equal($"{Audience}/access_as_user");
        root.GetProperty("resource").GetString().Should().Be("http://localhost/mcp");
    }

    [Fact]
    public async Task Transport_WithAuthEnabled_IsStateless()
    {
        await using var app = await StartAsync();

        app.Services.GetRequiredService<IOptions<HttpServerTransportOptions>>().Value.Stateless.Should().BeTrue();

        using var response = await PostAsync(app, Initialize, Token());

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.Contains("Mcp-Session-Id").Should().BeFalse();
    }

    [Fact]
    public async Task ForwardedHeaders_WhenTrusted_ShapeTheMetadataUrl()
    {
        _obo.Failure = new MsalServiceException("invalid_grant", "failed");
        await using var app = await StartAsync(("Http:TrustForwardedHeaders", "true"));

        using var response = await PostAsync(app, ToolsList, Token(), ("X-Forwarded-Host", "mcp.example.com"), ("X-Forwarded-Proto", "https"));

        Challenge(response).Should().Contain($"resource_metadata=\"https://mcp.example.com{MetadataPath}\"");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Health_WithoutToken_Returns200(bool authEnabled)
    {
        await using var app = await StartAsync(("Authentication:Enabled", authEnabled.ToString()));
        using var client = app.GetTestClient();

        using var response = await client.GetAsync("/health", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("Http:BindAddress", "0.0.0.0")]
    [InlineData("Kestrel:Endpoints:Public:Url", "http://0.0.0.0:5001")]
    [InlineData("Kestrel:Endpoints:Public:Url", "http://*:5001")]
    public async Task Start_WithAuthDisabledAndNonLoopbackBind_Throws(string key, string value)
    {
        var start = () => StartAsync(("Authentication:Enabled", "false"), ("Http:AllowedHosts:0", "example.com"), (key, value));

        (await start.Should().ThrowAsync<OptionsValidationException>())
            .Which.Message.Should().Contain("Authentication:Enabled=true");
    }

    [Fact]
    public async Task Mcp_WithAuthDisabledOnLoopback_ListsToolsWithoutToken()
    {
        await using var app = await StartAsync(("Authentication:Enabled", "false"));

        using var response = await PostAsync(app, ToolsList, token: null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
            .Should().Contain("list_semantic_models");
        _obo.Calls.Should().Be(0);
    }

    [Fact]
    public void GetStartupValidationErrors_WithAggregatedValidationFailures_ReturnsAllMessages()
    {
        var exception = new AggregateException(
            new OptionsValidationException("a", typeof(string), ["first", "second"]),
            new OptionsValidationException("b", typeof(string), ["third"]));

        HttpHostExtensions.GetStartupValidationErrors(exception).Should().Equal("first", "second", "third");
    }

    [Fact]
    public void GetStartupValidationErrors_WithUnrelatedException_ReturnsNull()
    {
        var mixed = new AggregateException(
            new OptionsValidationException("a", typeof(string), ["first"]),
            new InvalidOperationException("boom"));

        HttpHostExtensions.GetStartupValidationErrors(new InvalidOperationException("boom")).Should().BeNull();
        HttpHostExtensions.GetStartupValidationErrors(mixed).Should().BeNull();
    }

    // Backlog B1
    [Theory]
    [InlineData($"https://login.microsoftonline.us/{TenantId}/v2.0", null, HttpStatusCode.OK)]
    [InlineData(Authority, null, HttpStatusCode.Unauthorized)]
    [InlineData($"https://sts.windows.net/{TenantId}/", null, HttpStatusCode.Unauthorized)]
    [InlineData("https://v1.example/", "https://v1.example/", HttpStatusCode.OK)]
    public async Task Mcp_WithSovereignInstance_AcceptsOnlyDerivedIssuers(
        string issuer,
        string? v1Issuer,
        HttpStatusCode expected)
    {
        _metadataIssuer = "https://metadata.invalid/";
        await using var app = await StartAsync(
            ("Authentication:Instance", "https://login.microsoftonline.us/"),
            ("Authentication:V1Issuer", v1Issuer!));

        using var response = await PostAsync(app, ToolsList, Token(issuer: issuer));

        response.StatusCode.Should().Be(expected);
    }

    // Backlog B14
    [Theory]
    [InlineData("https://mcp.example.com/", "https://mcp.example.com")]
    [InlineData("", "http://localhost")]
    public async Task Mcp_With401FromSdkOrGate_EmitsSameResourceMetadata(string publicBaseUrl, string expectedBase)
    {
        _obo.Failure = new MsalServiceException("invalid_grant", "failed");
        await using var app = await StartAsync(("Http:PublicBaseUrl", publicBaseUrl));
        var expected = $"resource_metadata=\"{expectedBase}{MetadataPath}\"";

        using var fromSdk = await PostAsync(app, ToolsList, token: null);
        using var fromGate = await PostAsync(app, ToolsList, Token());

        fromSdk.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        fromGate.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _obo.Calls.Should().Be(1);
        Challenge(fromSdk).Should().Be($"Bearer {expected}");
        Challenge(fromGate).Should().Contain(expected);

        // The document stays reachable when a proxy forwards to another scheme and host than the public ones.
        using var client = app.GetTestClient();
        using var metadata = await client.GetAsync(MetadataPath, TestContext.Current.CancellationToken);
        metadata.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // Backlog B13
    [Theory]
    [InlineData("Http:KnownProxies:0", "10.0.0.1", "10.0.0.1", true)]
    [InlineData("Http:KnownProxies:0", "10.0.0.1", "192.0.2.9", false)]
    [InlineData("Http:KnownProxies:0", "10.0.0.1", "127.0.0.1", false)]
    [InlineData("Http:KnownNetworks:0", "10.1.0.0/16", "10.1.255.255", true)]
    [InlineData("Http:KnownNetworks:0", "10.1.0.0/16", "10.2.0.0", false)]
    public async Task ForwardedHeaders_WithKnownSources_AreAppliedOnlyFromThem(
        string key,
        string value,
        string remoteIp,
        bool applied)
    {
        await using var app = await StartAsync(("Http:TrustForwardedHeaders", "true"), (key, value));

        using var response = await PostAsync(
            app, ToolsList, token: null, (RemoteIpHeader, remoteIp), ("X-Forwarded-Host", "mcp.example.com"));

        Challenge(response).Should().Contain(
            $"resource_metadata=\"http://{(applied ? "mcp.example.com" : "localhost")}{MetadataPath}\"");
        _logs.Warnings.Should().NotContain(message => message.Contains("from any source"));
    }

    // Backlog B13
    [Fact]
    public async Task ForwardedHeaders_WithoutKnownSources_AreAppliedFromAnySourceAndWarn()
    {
        await using var app = await StartAsync(("Http:TrustForwardedHeaders", "true"));

        using var response = await PostAsync(
            app, ToolsList, token: null, (RemoteIpHeader, "192.0.2.9"), ("X-Forwarded-Host", "mcp.example.com"));

        Challenge(response).Should().Contain($"resource_metadata=\"http://mcp.example.com{MetadataPath}\"");
        _logs.Warnings.Should().ContainSingle(message => message.Contains("trusting forwarded headers from any source"));
    }

    private async Task<WebApplication> StartAsync(params (string Key, string Value)[] settings)
    {
        var values = new Dictionary<string, string?>
        {
            ["Fabric:WorkspaceId"] = "workspace-abc",
            ["Authentication:Enabled"] = "true",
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
            builder.Services.AddSingleton<IOnBehalfOfClient>(_obo);
            builder.Services.AddSingleton<IStartupFilter, RemoteIpStartupFilter>();
            builder.Logging.AddProvider(_logs);
            builder.Services.AddHttpClient(FabricHttpClientNames.PowerBi).ConfigurePrimaryHttpMessageHandler(() => _fabric);
            builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Configuration = new OpenIdConnectConfiguration { Issuer = _metadataIssuer };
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

    private string Token(
        string issuer = Authority,
        string audience = Audience,
        string? scope = "other access_as_user",
        DateTime? expires = null)
    {
        var expiry = expires ?? DateTime.UtcNow.AddHours(1);
        var claims = new Dictionary<string, object> { ["sub"] = "user" };
        if (scope is not null)
        {
            claims["scp"] = scope;
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Claims = claims,
            IssuedAt = expiry.AddHours(-1),
            NotBefore = expiry.AddHours(-1),
            Expires = expiry,
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(_rsa), SecurityAlgorithms.RsaSha256)
        });
    }

    private static async Task<HttpResponseMessage> PostAsync(
        WebApplication app,
        string body,
        string? token,
        params (string Name, string Value)[] headers)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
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

    private static string Challenge(HttpResponseMessage response)
        => string.Join(", ", response.Headers.GetValues("WWW-Authenticate"));

    // The test server has no connection address; this one takes it from a request header.
    private sealed class RemoteIpStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, following) =>
            {
                if (context.Request.Headers.TryGetValue(RemoteIpHeader, out var value))
                {
                    context.Connection.RemoteIpAddress = IPAddress.Parse(value.ToString());
                }

                return following(context);
            });
            next(app);
        };
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider, ILogger
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Warnings { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings.Enqueue(formatter(state, exception));
            }
        }

        public void Dispose()
        {
        }
    }

    private sealed class FakeOnBehalfOfClient : IOnBehalfOfClient
    {
        public Exception? Failure { get; set; }

        public int Calls => Assertions.Count;

        public List<string> Assertions { get; } = [];

        public List<string> Scopes { get; } = [];

        public Task<AccessToken> AcquireTokenOnBehalfOfAsync(
            string userAssertion,
            IReadOnlyList<string> scopes,
            bool forceRefresh,
            CancellationToken cancellationToken)
        {
            Assertions.Add(userAssertion);
            Scopes.AddRange(scopes);

            return Failure is null
                ? Task.FromResult(new AccessToken("obo-token", DateTimeOffset.UtcNow.AddHours(1)))
                : Task.FromException<AccessToken>(Failure);
        }
    }
}
