using System.Net;
using System.Net.Http.Headers;
using AwesomeAssertions;
using Azure.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moedim.Mcp.Fabric.Extensions;
using Moedim.Mcp.Fabric.Services.Http;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

public class ResilienceTests
{
    private static ServiceProvider BuildProvider(
        string clientName, StubHttpMessageHandler stub, TokenCredential credential, TimeProvider? timeProvider = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Fabric:WorkspaceId"] = "w" })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton(credential);
        if (timeProvider is not null)
        {
            services.AddSingleton(timeProvider);
        }

        services.AddFabricSemanticModel(configuration);
        services.AddHttpClient(clientName).ConfigurePrimaryHttpMessageHandler(() => stub);
        return services.BuildServiceProvider();
    }

    private static async Task<(HttpStatusCode Status, StubHttpMessageHandler Stub)> SendAsync(
        TimeSpan retryAfter, TimeProvider? timeProvider, params HttpStatusCode[] statuses)
    {
        var queue = new Queue<HttpStatusCode>(statuses);
        var stub = new StubHttpMessageHandler(_ =>
        {
            var response = TestData.Json("{}", queue.Dequeue());
            response.Headers.RetryAfter = new RetryConditionHeaderValue(retryAfter);
            return response;
        });
        await using var provider = BuildProvider(FabricHttpClientNames.PowerBi, stub, new FakeTokenCredential(), timeProvider);

        var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(FabricHttpClientNames.PowerBi);
        using var result = await client.GetAsync("groups", TestContext.Current.CancellationToken);
        return (result.StatusCode, stub);
    }

    [Theory]
    [InlineData(FabricHttpClientNames.PowerBi, "https://analysis.windows.net/powerbi/api/.default")]
    [InlineData(FabricHttpClientNames.FabricCore, "https://api.fabric.microsoft.com/.default")]
    public async Task NamedClient_SendsRequest_UsesAudienceScope(string clientName, string scope)
    {
        var credential = new FakeTokenCredential();
        var stub = new StubHttpMessageHandler(TestData.Json("{}"));
        await using var provider = BuildProvider(clientName, stub, credential);

        var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(clientName);
        using var response = await client.GetAsync("items", TestContext.Current.CancellationToken);

        credential.Scopes.Should().Equal(scope);
        stub.Requests.Should().ContainSingle().Which.Authorization.Should().Be("Bearer token-1");
    }

    [Fact]
    public async Task Send_With429RetryAfter_WaitsForHeaderDelay()
    {
        var delay = TimeSpan.FromSeconds(7);
        var time = new SkippingTimeProvider(delay);

        var (status, stub) = await SendAsync(delay, time, HttpStatusCode.TooManyRequests, HttpStatusCode.OK);

        status.Should().Be(HttpStatusCode.OK);
        stub.Requests.Should().HaveCount(2);
        time.Skipped.Should().Be(1, "the retry delay must be the one the Retry-After header asked for");
    }

    [Fact]
    public async Task Send_With429ThenOk_RetriesOnceWithAuthentication()
    {
        var (status, stub) = await SendAsync(TimeSpan.Zero, null, HttpStatusCode.TooManyRequests, HttpStatusCode.OK);

        status.Should().Be(HttpStatusCode.OK);
        stub.Requests.Should().HaveCount(2);
        stub.Requests.Should().OnlyContain(r => r.Authorization == "Bearer token-1");
    }

    [Fact]
    public async Task Send_With400_DoesNotRetry()
    {
        var (status, stub) = await SendAsync(TimeSpan.Zero, null, HttpStatusCode.BadRequest, HttpStatusCode.OK);

        status.Should().Be(HttpStatusCode.BadRequest);
        stub.Requests.Should().ContainSingle();
    }

    /// <summary>Fires timers of exactly one duration at once and counts them, so no test waits in real time.</summary>
    private sealed class SkippingTimeProvider(TimeSpan skip) : TimeProvider
    {
        private int _skipped;

        public int Skipped => _skipped;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime == skip)
            {
                Interlocked.Increment(ref _skipped);
                dueTime = TimeSpan.Zero;
            }

            return System.CreateTimer(callback, state, dueTime, period);
        }
    }
}
