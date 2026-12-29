using System.Net;
using System.Net.Sockets;
using System.Text;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moedim.Mcp.Fabric.Extensions;
using Moedim.Mcp.Fabric.Services.Http;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

/// <summary>
/// The real host on real Kestrel sockets, called over TCP on the local machine only.
/// </summary>
[Trait("Category", "Kestrel")]
public sealed class KestrelListenTests : IDisposable
{
    private const string ToolsList = """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""";

    private readonly TestJwtIssuer _issuer = new();
    private readonly PerUserOnBehalfOfClient _obo = new();

    public void Dispose() => _issuer.Dispose();

    [Fact]
    public async Task BuildFabricHttpApp_WithLoopbackBind_ServesHealthAndChallengesOverTcp()
    {
        // Kestrel refuses port 0 for "localhost", which is how the host listens on a loopback bind address.
        var port = FreeLoopbackPort();

        await RunAsync("127.0.0.1", port, async (client, address) =>
        {
            address.Host.Should().Be("localhost");
            address.Port.Should().Be(port);

            await AssertHealthAndChallengeAsync(client);
        });
    }

    [Fact]
    public async Task BuildFabricHttpApp_WithAnyAddressBindAndAuth_ServesOnlyAuthenticatedMcpOverTcp()
    {
        await RunAsync("0.0.0.0", 0, async (client, address) =>
        {
            // A wildcard socket, not the loopback fallback.
            address.Host.Should().BeOneOf("[::]", "0.0.0.0");
            address.Port.Should().BeGreaterThan(0);

            await AssertHealthAndChallengeAsync(client);
            _obo.Calls.Should().BeEmpty();

            using var request = McpRequest();
            request.Headers.Add("Authorization", $"Bearer {_issuer.Token("alice")}");
            using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
                .Should().Contain("list_semantic_models");
            _obo.Calls.Should().ContainSingle().Which.Subject.Should().Be("alice");
        });
    }

    private static async Task AssertHealthAndChallengeAsync(HttpClient client)
    {
        using var health = await client.GetAsync("/health", TestContext.Current.CancellationToken);
        health.StatusCode.Should().Be(HttpStatusCode.OK);

        using var request = McpRequest();
        using var challenge = await client.SendAsync(request, TestContext.Current.CancellationToken);
        challenge.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        challenge.Headers.GetValues("WWW-Authenticate").Should().ContainSingle()
            .Which.Should().Contain("resource_metadata=");
    }

    private static HttpRequestMessage McpRequest()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(ToolsList, Encoding.UTF8, "application/json")
        };
        request.Headers.Add("Accept", "application/json, text/event-stream");
        return request;
    }

    private static int FreeLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>Starts the host, calls it on localhost at the port Kestrel reports, and stops it.</summary>
    private async Task RunAsync(string bindAddress, int port, Func<HttpClient, Uri, Task> assert)
    {
        await using var app = HttpHostExtensions.BuildFabricHttpApp([], port, disableHttpsRedirect: true, builder =>
        {
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Fabric:WorkspaceId"] = "workspace-abc",
                ["Authentication:Enabled"] = "true",
                ["Authentication:TenantId"] = TestJwtIssuer.TenantId,
                ["Authentication:ClientId"] = TestJwtIssuer.ClientId,
                ["Authentication:ClientSecret"] = "not-a-real-secret",
                ["Http:BindAddress"] = bindAddress,
                ["Http:AllowedHosts:0"] = "localhost",
                ["AzureMonitor:ConnectionString"] = ""
            });
            builder.Services.AddSingleton<IOnBehalfOfClient>(_obo);
            builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Configuration = _issuer.CreateConfiguration();
                options.ConfigurationManager = null;
            });
        });

        try
        {
            await app.StartAsync(TestContext.Current.CancellationToken);

            var listening = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
            var address = new Uri(listening.Addresses.Should().ContainSingle().Subject);

            // No proxy: the request must reach this machine's socket directly.
            using var handler = new SocketsHttpHandler { UseProxy = false };
            using var client = new HttpClient(handler) { BaseAddress = new Uri($"http://localhost:{address.Port}") };

            await assert(client, address);
        }
        finally
        {
            await app.StopAsync(CancellationToken.None);
        }
    }
}
