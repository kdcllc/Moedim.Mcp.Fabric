using AwesomeAssertions;
using Azure.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moedim.Mcp.Fabric.Configuration;
using Moedim.Mcp.Fabric.Extensions;
using Moedim.Mcp.Fabric.Services;
using Moedim.Mcp.Fabric.Services.Http;
using Moedim.Mcp.Fabric.Services.Query;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

public class ServiceCollectionExtensionsTests
{
    [Fact]
    public void AddFabricSemanticModel_WithValidConfig_RegistersDependencies()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Fabric:WorkspaceId"] = "workspace-1",
                ["Fabric:DefaultDatasetId"] = "dataset-1",
                ["Fabric:ApiBaseUrl"] = "https://api.powerbi.com/v1.0/myorg",
                ["Fabric:HttpTimeoutSeconds"] = "45"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddFabricSemanticModel(configuration);

        var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IFabricSemanticModelService>().Should().NotBeNull();
        var options = provider.GetRequiredService<IOptions<FabricOptions>>().Value;
        options.WorkspaceId.Should().Be("workspace-1");
        options.HttpTimeoutSeconds.Should().Be(45);

        var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient("FabricAPI");
        client.Timeout.Should().Be(Timeout.InfiniteTimeSpan);
        client.DefaultRequestHeaders.Accept.ToString().Should().Contain("application/json");
    }

    [Fact]
    public void AddFabricSemanticModel_WithMissingWorkspaceId_ThrowsValidationException()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Fabric:ApiBaseUrl"] = "https://api.powerbi.com/v1.0/myorg"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddFabricSemanticModel(configuration);

        var provider = services.BuildServiceProvider();

        Action action = () => provider.GetRequiredService<IOptions<FabricOptions>>().Value.WorkspaceId.Should().NotBeNull();

        action.Should().Throw<OptionsValidationException>();
    }

    private static ServiceProvider Build(string? endpoint = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Fabric:WorkspaceId"] = "workspace-1",
                ["Fabric:QueryEndpoint"] = endpoint
            })
            .Build();
        var services = new ServiceCollection();
        services.AddFabricSemanticModel(configuration);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void AddFabricSemanticModel_ByDefault_ResolvesArrowExecutor()
    {
        using var provider = Build();

        provider.GetRequiredService<IDaxQueryExecutor>().Should().BeOfType<ArrowDaxQueryExecutor>();
    }

    [Fact]
    public void AddFabricSemanticModel_WithJsonEndpoint_ResolvesJsonExecutor()
    {
        using var provider = Build("Json");

        provider.GetRequiredService<IDaxQueryExecutor>().Should().BeOfType<JsonDaxQueryExecutor>();
    }

    [Fact]
    public void AddFabricSemanticModel_TokenCredential_IsSingleton()
    {
        using var provider = Build();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        first.ServiceProvider.GetRequiredService<TokenCredential>()
            .Should().BeSameAs(second.ServiceProvider.GetRequiredService<TokenCredential>());
    }

    [Fact]
    public void AddFabricSemanticModel_WithUnknownEndpoint_FailsValidation()
    {
        using var provider = Build("7");

        var action = () => provider.GetRequiredService<IOptions<FabricOptions>>().Value;

        action.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void AddFabricSemanticModel_InStdioComposition_ResolvesCachingOutboundCredential()
    {
        using var provider = Build();

        var credential = provider.GetRequiredKeyedService<TokenCredential>(FabricHttpClientNames.OutboundCredentialKey);

        credential.Should().BeOfType<CachingTokenCredential>()
            .And.BeSameAs(provider.GetRequiredService<CachingTokenCredential>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AddFabricOnBehalfOf_InEitherCallOrder_ResolvesOnBehalfOfOutboundCredential(bool onBehalfOfFirst)
    {
        var configuration = OnBehalfOfConfiguration();
        var services = new ServiceCollection();
        services.AddLogging();
        if (onBehalfOfFirst)
        {
            services.AddFabricOnBehalfOf(configuration);
            services.AddFabricSemanticModel(configuration);
        }
        else
        {
            services.AddFabricSemanticModel(configuration);
            services.AddFabricOnBehalfOf(configuration);
        }

        using var provider = services.BuildServiceProvider();

        provider.GetKeyedServices<TokenCredential>(FabricHttpClientNames.OutboundCredentialKey)
            .Should().ContainSingle().Which.Should().BeOfType<OnBehalfOfTokenCredential>();
        provider.GetRequiredKeyedService<TokenCredential>(FabricHttpClientNames.OutboundCredentialKey)
            .Should().BeOfType<OnBehalfOfTokenCredential>();
    }

    [Fact]
    public async Task AddFabricOnBehalfOf_WithOneCredentialSource_PassesStartupValidation()
    {
        var services = new ServiceCollection();
        services.AddFabricOnBehalfOf(OnBehalfOfConfiguration());
        using var provider = services.BuildServiceProvider();

        var validate = () => provider.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(TestContext.Current.CancellationToken);

        await validate.Should().NotThrowAsync();
    }

    [Fact]
    public async Task AddFabricOnBehalfOf_WithTwoCredentialSources_FailsStartupValidation()
    {
        var services = new ServiceCollection();
        services.AddFabricOnBehalfOf(OnBehalfOfConfiguration(("Authentication:UseManagedIdentity", "true")));
        using var provider = services.BuildServiceProvider();

        var validate = () => provider.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(TestContext.Current.CancellationToken);

        (await validate.Should().ThrowAsync<OptionsValidationException>())
            .Which.Failures.Should().ContainSingle().Which.Should().StartWith("Exactly one of").And.Contain("found 2");
    }

    private static IConfiguration OnBehalfOfConfiguration(params (string Key, string Value)[] settings)
    {
        var values = new Dictionary<string, string?>
        {
            ["Fabric:WorkspaceId"] = "workspace-1",
            ["Authentication:Enabled"] = "true",
            ["Authentication:TenantId"] = TestJwtIssuer.TenantId,
            ["Authentication:ClientId"] = TestJwtIssuer.ClientId,
            ["Authentication:ClientSecret"] = "not-a-real-secret"
        };
        foreach (var (key, value) in settings)
        {
            values[key] = value;
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }
}
