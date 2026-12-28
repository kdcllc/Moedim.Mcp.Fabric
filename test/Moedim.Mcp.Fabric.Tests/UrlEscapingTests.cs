using AwesomeAssertions;
using Moedim.Mcp.Fabric.Configuration;
using Moedim.Mcp.Fabric.Services;
using Moedim.Mcp.Fabric.Services.Query;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

public class UrlEscapingTests
{
    private const string Raw = "a/b?c";
    private const string DatasetPath = "/groups/a%2Fb%3Fc/datasets/a%2Fb%3Fc";

    private static StubHttpMessageHandler Handler() => new(_ => TestData.Json("""{"value":[],"results":[]}"""));

    private static async Task<string> RequestedUriAsync(Func<FabricSemanticModelService, CancellationToken, Task> call)
    {
        var handler = Handler();
        var factory = new StubHttpClientFactory(handler);
        var options = TestData.Options(FabricQueryEndpoint.Json);
        var json = new JsonDaxQueryExecutor(factory, options);
        await call(new FabricSemanticModelService(factory, options, json, json), TestContext.Current.CancellationToken);
        return handler.Requests.Should().ContainSingle().Which.Uri.AbsoluteUri;
    }

    [Fact]
    public async Task GetDatasetDetailsAsync_WithReservedCharacters_EscapesIds()
        => (await RequestedUriAsync((s, ct) => s.GetDatasetDetailsAsync(Raw, Raw, ct)))
            .Should().EndWith(DatasetPath);

    [Fact]
    public async Task GetSemanticModelMetadataAsync_WithReservedCharacters_EscapesIdsInTablesUrl()
        => (await RequestedUriAsync((s, ct) => s.GetSemanticModelMetadataAsync(Raw, Raw, ct)))
            .Should().EndWith(DatasetPath + "/tables");

    [Fact]
    public async Task GetDatasourcesAsync_WithReservedCharacters_EscapesIds()
        => (await RequestedUriAsync((s, ct) => s.GetDatasourcesAsync(Raw, Raw, ct)))
            .Should().EndWith(DatasetPath + "/datasources");

    [Fact]
    public async Task GetDatasetParametersAsync_WithReservedCharacters_EscapesIds()
        => (await RequestedUriAsync((s, ct) => s.GetDatasetParametersAsync(Raw, Raw, ct)))
            .Should().EndWith(DatasetPath + "/parameters");

    [Fact]
    public async Task GetRefreshHistoryAsync_WithReservedCharacters_EscapesIds()
        => (await RequestedUriAsync((s, ct) => s.GetRefreshHistoryAsync(Raw, Raw, cancellationToken: ct)))
            .Should().Contain(DatasetPath + "/refreshes");

    [Fact]
    public async Task GetDatasetUsersAsync_WithReservedCharacters_EscapesIds()
        => (await RequestedUriAsync((s, ct) => s.GetDatasetUsersAsync(Raw, Raw, ct)))
            .Should().EndWith(DatasetPath + "/users");

    [Fact]
    public async Task ListDatasetsAsync_WithReservedCharacters_EscapesWorkspaceId()
        => (await RequestedUriAsync((s, ct) => s.ListDatasetsAsync(Raw, ct)))
            .Should().EndWith("/groups/a%2Fb%3Fc/datasets");

    [Fact]
    public async Task ArrowExecuteAsync_WithReservedCharacters_EscapesIds()
    {
        var handler = Handler();
        var executor = new ArrowDaxQueryExecutor(new StubHttpClientFactory(handler), TestData.Options());

        await executor.ExecuteAsync(new DaxExecutionRequest(Raw, Raw, "EVALUATE T", 1), TestContext.Current.CancellationToken);

        handler.Requests.Should().ContainSingle().Which.Uri.AbsoluteUri.Should().EndWith(DatasetPath + "/executeDaxQueries");
    }

    [Fact]
    public async Task JsonExecuteAsync_WithReservedCharacters_EscapesIds()
    {
        var handler = Handler();
        var executor = new JsonDaxQueryExecutor(new StubHttpClientFactory(handler), TestData.Options());

        await executor.ExecuteAsync(new DaxExecutionRequest(Raw, Raw, "EVALUATE T", 1), TestContext.Current.CancellationToken);

        handler.Requests.Should().ContainSingle().Which.Uri.AbsoluteUri.Should().EndWith(DatasetPath + "/executeQueries");
    }
}
