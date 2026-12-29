using AwesomeAssertions;
using Moedim.Mcp.Fabric.Configuration;
using Moedim.Mcp.Fabric.Services;
using Moedim.Mcp.Fabric.Services.Query;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

public class UrlEscapingTests
{
    private const string Raw = "a b%c";
    private const string DatasetPath = "/groups/a%20b%25c/datasets/a%20b%25c";

    private static StubHttpMessageHandler Handler() => new(_ => TestData.Json("""{"value":[],"results":[]}"""));

    private static async Task<string> RequestedUriAsync(Func<FabricSemanticModelService, CancellationToken, Task> call)
    {
        var handler = Handler();
        var factory = new StubHttpClientFactory(handler);
        var options = TestData.Options(FabricQueryEndpoint.Json);
        var json = new JsonDaxQueryExecutor(factory, options);
        await call(new FabricSemanticModelService(factory, options, json), TestContext.Current.CancellationToken);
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
            .Should().EndWith("/groups/a%20b%25c/datasets");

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

    public static TheoryData<string> RejectedIds() => new() { "", ".", "..", "a/b?c", "a/b", "a\\b", "a?b", "a#b" };

    [Theory]
    [MemberData(nameof(RejectedIds))]
    public async Task ServiceCalls_WithInvalidId_FailWithoutRequest(string id)
    {
        var handler = Handler();
        var factory = new StubHttpClientFactory(handler);
        var options = TestData.Options(FabricQueryEndpoint.Json);
        var service = new FabricSemanticModelService(factory, options, new JsonDaxQueryExecutor(factory, options));
        var ct = TestContext.Current.CancellationToken;

        foreach (var (datasetId, workspaceId, expected) in new[] { (id, "ws", "Invalid dataset id"), ("ds", id, "Invalid workspace id") })
        {
            string?[] errors =
            [
                (await service.ExecuteDAXQueryAsync("EVALUATE T", datasetId, workspaceId, ct)).Error,
                (await service.GetSemanticModelMetadataAsync(datasetId, workspaceId, ct)).Error,
                (await service.GetDatasetDetailsAsync(datasetId, workspaceId, ct)).Error,
                (await service.GetDatasourcesAsync(datasetId, workspaceId, ct)).Error,
                (await service.GetDatasetParametersAsync(datasetId, workspaceId, ct)).Error,
                (await service.GetRefreshHistoryAsync(datasetId, workspaceId, cancellationToken: ct)).Error,
                (await service.GetDatasetUsersAsync(datasetId, workspaceId, ct)).Error,
                (await service.AggregateDataAsync("T", "C", "SUM", datasetId, workspaceId, ct)).Error,
                (await service.GetDistinctValuesAsync("T", "C", datasetId, workspaceId, ct)).Error
            ];

            errors.Should().AllBe(expected);
        }

        (await service.ListDatasetsAsync(id, ct)).Error.Should().Be("Invalid workspace id");
        handler.Requests.Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(RejectedIds))]
    public async Task Executors_WithInvalidId_FailWithoutRequest(string id)
    {
        var handler = Handler();
        var factory = new StubHttpClientFactory(handler);
        IDaxQueryExecutor[] executors =
            [new ArrowDaxQueryExecutor(factory, TestData.Options()), new JsonDaxQueryExecutor(factory, TestData.Options())];

        foreach (var executor in executors)
        {
            var dataset = await executor.ExecuteAsync(new DaxExecutionRequest("ws", id, "EVALUATE T", 1), TestContext.Current.CancellationToken);
            var workspace = await executor.ExecuteAsync(new DaxExecutionRequest(id, "ds", "EVALUATE T", 1), TestContext.Current.CancellationToken);

            dataset.Error.Should().Be("Invalid dataset id");
            workspace.Error.Should().Be("Invalid workspace id");
        }

        handler.Requests.Should().BeEmpty();
    }
}
