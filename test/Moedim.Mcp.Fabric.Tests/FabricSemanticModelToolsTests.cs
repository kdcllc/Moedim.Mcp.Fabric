using System.Reflection;
using AwesomeAssertions;
using Moedim.Mcp.Fabric.Models;
using Moedim.Mcp.Fabric.Services;
using Moedim.Mcp.Fabric.Tools;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

public class FabricSemanticModelToolsTests
{
    [Fact]
    public async Task QuerySemanticModel_WhenServiceSucceeds_ReturnsFormattedText()
    {
        var service = new StubService
        {
            QueryResponse = new FabricResponse<QueryResult>
            {
                Success = true,
                FormattedText = "ok"
            }
        };
        var tools = new FabricSemanticModelTools(service);

        var result = await tools.QuerySemanticModel("EVALUATE ROW('x')", cancellationToken: TestContext.Current.CancellationToken);

        result.Content.Should().ContainSingle().Which.Should().BeOfType<TextContentBlock>()
            .Which.Text.Should().Be("ok");
    }

    [Fact]
    public async Task GetSemanticModelMetadata_WhenServiceSucceeds_ReturnsFormattedText()
    {
        var service = new StubService
        {
            MetadataResponse = new FabricResponse<SemanticModelMetadata>
            {
                Success = true,
                FormattedText = "Tables"
            }
        };
        var tools = new FabricSemanticModelTools(service);

        var result = await tools.GetSemanticModelMetadata(cancellationToken: TestContext.Current.CancellationToken);

        result.Content.Should().ContainSingle().Which.Should().BeOfType<TextContentBlock>()
            .Which.Text.Should().Be("Tables");
    }

    [Fact]
    public async Task GetDistinctValues_WhenServiceFails_ReturnsError()
    {
        var service = new StubService
        {
            DistinctValuesResponse = new FabricResponse<DistinctValuesResult>
            {
                Success = false,
                Error = "bad"
            }
        };
        var tools = new FabricSemanticModelTools(service);

        var result = await tools.GetDistinctValues("Sales", "Category", cancellationToken: TestContext.Current.CancellationToken);

        result.Content.Should().ContainSingle().Which.Should().BeOfType<TextContentBlock>()
            .Which.Text.Should().Be("Error: bad");
        result.IsError.Should().BeTrue();
    }

    [Fact]
    public void Tools_WhenReflected_DeclareReadOnlyIdempotentNonDestructive()
    {
        var attributes = typeof(FabricSemanticModelTools).GetMethods()
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>())
            .OfType<McpServerToolAttribute>()
            .ToList();

        attributes.Should().HaveCount(11);
        attributes.Should().OnlyContain(a => a.ReadOnly && a.Idempotent && !a.Destructive);
        attributes.Should().ContainSingle(a => a.Name == "list_workspaces");
    }

    public static TheoryData<string, string> TextTools => new()
    {
        { "list_semantic_models", "No datasets found" },
        { "get_dataset_details", "No details found" },
        { "get_dataset_datasources", "No datasources found" },
        { "get_dataset_parameters", "No parameters found" },
        { "get_dataset_refresh_history", "No refresh history found" },
        { "get_dataset_users", "No users found" },
        { "aggregate_data", "Aggregation completed" },
        { "list_workspaces", "No workspaces found" }
    };

    [Theory]
    [MemberData(nameof(TextTools))]
    public async Task TextTool_WhenServiceSucceeds_ReturnsTextResult(string toolName, string defaultMessage)
    {
        var tools = new FabricSemanticModelTools(StubService.ForTextTools(success: true, formattedText: "formatted"));

        var result = await InvokeTextToolAsync(tools, toolName, TestContext.Current.CancellationToken);

        defaultMessage.Should().NotBe("formatted");
        TextOf(result).Should().Be("formatted");
        result.IsError.Should().BeFalse();
        result.StructuredContent.Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(TextTools))]
    public async Task TextTool_WithoutFormattedText_ReturnsDefaultMessage(string toolName, string defaultMessage)
    {
        var tools = new FabricSemanticModelTools(StubService.ForTextTools(success: true, formattedText: null));

        var result = await InvokeTextToolAsync(tools, toolName, TestContext.Current.CancellationToken);

        TextOf(result).Should().Be(defaultMessage);
        result.IsError.Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(TextTools))]
    public async Task TextTool_WhenServiceFails_SetsIsError(string toolName, string defaultMessage)
    {
        var tools = new FabricSemanticModelTools(StubService.ForTextTools(success: false, formattedText: defaultMessage));

        var result = await InvokeTextToolAsync(tools, toolName, TestContext.Current.CancellationToken);

        result.IsError.Should().BeTrue();
        TextOf(result).Should().Be("Error: boom");
        result.StructuredContent.Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(TextTools))]
    public async Task TextTool_WhenServiceThrows_ReturnsSanitizedErrorResult(string toolName, string defaultMessage)
    {
        var service = new StubService { Failure = new InvalidOperationException("denied at https://internal.example/secret") };

        var result = await InvokeTextToolAsync(new FabricSemanticModelTools(service), toolName, TestContext.Current.CancellationToken);

        result.IsError.Should().BeTrue();
        TextOf(result).Should().Be("Error: denied at [url removed]").And.NotBe(defaultMessage);
    }

    [Theory]
    [MemberData(nameof(TextTools))]
    public async Task TextTool_WhenCancelled_PropagatesCancellation(string toolName, string defaultMessage)
    {
        var service = new StubService { Failure = new OperationCanceledException(defaultMessage) };

        var act = () => InvokeTextToolAsync(new FabricSemanticModelTools(service), toolName, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Theory]
    [MemberData(nameof(TextTools))]
    public async Task TextTool_WithEmptyFormattedText_ReturnsDefaultMessage(string toolName, string defaultMessage)
    {
        var tools = new FabricSemanticModelTools(StubService.ForTextTools(success: true, formattedText: string.Empty));

        var result = await InvokeTextToolAsync(tools, toolName, TestContext.Current.CancellationToken);

        TextOf(result).Should().Be(defaultMessage);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task DataTool_WithoutFormattedText_ReturnsDefaultMessage(string? formattedText)
    {
        var service = new StubService
        {
            QueryResponse = new() { Success = true, FormattedText = formattedText! }
        };

        var result = await new FabricSemanticModelTools(service)
            .QuerySemanticModel("EVALUATE T", cancellationToken: TestContext.Current.CancellationToken);

        TextOf(result).Should().Be("Query executed successfully");
    }

    [Fact]
    public async Task DataTool_WhenServiceThrows_ReturnsSanitizedErrorResult()
    {
        var service = new StubService { Failure = new InvalidOperationException("denied at https://internal.example/secret") };

        var result = await new FabricSemanticModelTools(service)
            .QuerySemanticModel("EVALUATE T", cancellationToken: TestContext.Current.CancellationToken);

        result.IsError.Should().BeTrue();
        TextOf(result).Should().Be("Error: denied at [url removed]");
    }

    public static TheoryData<string, object?[]> ForwardedArguments => new()
    {
        { "query_semantic_model", ["EVALUATE T", "ds-1", "ws-1"] },
        { "get_semantic_model_metadata", ["ds-1", "ws-1"] },
        { "get_distinct_values", ["Sales", "Amount", "ds-1", "ws-1"] },
        { "list_semantic_models", ["ws-1"] },
        { "get_dataset_details", ["ds-1", "ws-1"] },
        { "get_dataset_datasources", ["ds-1", "ws-1"] },
        { "get_dataset_parameters", ["ds-1", "ws-1"] },
        { "get_dataset_refresh_history", ["ds-1", 7, "ws-1"] },
        { "get_dataset_users", ["ds-1", "ws-1"] },
        { "aggregate_data", ["Sales", "Amount", "SUM", "ds-1", "ws-1"] }
    };

    [Theory]
    [MemberData(nameof(ForwardedArguments))]
    public async Task Tool_WithArguments_ForwardsThemToService(string toolName, object?[] expected)
    {
        // The stub records the arguments first; an unconfigured response then surfaces as an error result.
        var service = new StubService { Failure = new InvalidOperationException("stop") };
        var tools = new FabricSemanticModelTools(service);
        var ct = TestContext.Current.CancellationToken;

        _ = toolName switch
        {
            "query_semantic_model" => await tools.QuerySemanticModel("EVALUATE T", "ds-1", "ws-1", ct),
            "get_semantic_model_metadata" => await tools.GetSemanticModelMetadata("ds-1", "ws-1", ct),
            "get_distinct_values" => await tools.GetDistinctValues("Sales", "Amount", "ds-1", "ws-1", ct),
            "list_semantic_models" => await tools.ListSemanticModels("ws-1", ct),
            "get_dataset_details" => await tools.GetDatasetDetails("ds-1", "ws-1", ct),
            "get_dataset_datasources" => await tools.GetDatasetDatasources("ds-1", "ws-1", ct),
            "get_dataset_parameters" => await tools.GetDatasetParameters("ds-1", "ws-1", ct),
            "get_dataset_refresh_history" => await tools.GetDatasetRefreshHistory("ds-1", "ws-1", 7, ct),
            "get_dataset_users" => await tools.GetDatasetUsers("ds-1", "ws-1", ct),
            "aggregate_data" => await tools.AggregateData("Sales", "Amount", "SUM", "ds-1", "ws-1", ct),
            _ => throw new ArgumentOutOfRangeException(nameof(toolName), toolName, "Unknown tool")
        };

        service.LastArguments.Should().Equal(expected);
    }

    private static Task<CallToolResult> InvokeTextToolAsync(FabricSemanticModelTools tools, string toolName, CancellationToken cancellationToken)
        => toolName switch
        {
            "list_semantic_models" => tools.ListSemanticModels(cancellationToken: cancellationToken),
            "get_dataset_details" => tools.GetDatasetDetails(cancellationToken: cancellationToken),
            "get_dataset_datasources" => tools.GetDatasetDatasources(cancellationToken: cancellationToken),
            "get_dataset_parameters" => tools.GetDatasetParameters(cancellationToken: cancellationToken),
            "get_dataset_refresh_history" => tools.GetDatasetRefreshHistory(cancellationToken: cancellationToken),
            "get_dataset_users" => tools.GetDatasetUsers(cancellationToken: cancellationToken),
            "aggregate_data" => tools.AggregateData("Sales", "Amount", "SUM", cancellationToken: cancellationToken),
            "list_workspaces" => tools.ListWorkspaces(cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(toolName), toolName, "Unknown text tool")
        };

    private static string TextOf(CallToolResult result)
        => result.Content.Should().ContainSingle().Which.Should().BeOfType<TextContentBlock>().Which.Text;

    [Fact]
    public async Task QuerySemanticModel_WhenSucceeds_ReturnsStructuredRowsWithoutFormattedText()
    {
        var service = new StubService
        {
            QueryResponse = new()
            {
                Success = true,
                FormattedText = "ok",
                Data = new QueryResult
                {
                    Columns = ["Sales[Amount]"],
                    Rows = [new() { ["Sales[Amount]"] = 5 }],
                    FormattedText = "ok"
                }
            }
        };

        var result = await new FabricSemanticModelTools(service)
            .QuerySemanticModel("EVALUATE T", workspaceId: "ws-2", cancellationToken: TestContext.Current.CancellationToken);

        var json = result.StructuredContent!.Value;
        json.GetProperty("rows")[0].GetProperty("Sales[Amount]").GetInt32().Should().Be(5);
        json.EnumerateObject().Select(p => p.Name.ToLowerInvariant()).Should().NotContain("formattedtext");
        result.IsError.Should().NotBe(true);
        service.LastWorkspaceId.Should().Be("ws-2");
    }

    [Fact]
    public async Task GetDistinctValues_WhenSucceeds_ReturnsStructuredValuesAndText()
    {
        var service = new StubService
        {
            DistinctValuesResponse = new()
            {
                Success = true,
                FormattedText = "vals",
                Data = new DistinctValuesResult { Values = ["A"], FormattedText = "vals", Truncated = true, RowLimit = 1 }
            }
        };

        var result = await new FabricSemanticModelTools(service)
            .GetDistinctValues("T", "C", workspaceId: "ws-3", cancellationToken: TestContext.Current.CancellationToken);

        result.StructuredContent!.Value.GetProperty("values")[0].GetString().Should().Be("A");
        result.StructuredContent.Value.GetProperty("truncated").GetBoolean().Should().BeTrue();
        result.StructuredContent.Value.GetRawText().Should().NotContain("formattedText");
        result.Content.Should().ContainSingle().Which.Should().BeOfType<TextContentBlock>().Which.Text.Should().Be("vals");
        service.LastWorkspaceId.Should().Be("ws-3");
    }

    [Fact]
    public async Task GetSemanticModelMetadata_WhenFails_SetsIsErrorWithoutStructuredContent()
    {
        var service = new StubService { MetadataResponse = new() { Success = false, Error = "nope" } };

        var result = await new FabricSemanticModelTools(service)
            .GetSemanticModelMetadata(workspaceId: "ws-4", cancellationToken: TestContext.Current.CancellationToken);

        result.IsError.Should().BeTrue();
        result.StructuredContent.Should().BeNull();
        service.LastWorkspaceId.Should().Be("ws-4");
    }

    [Fact]
    public async Task QuerySemanticModel_WhenServiceThrows_ReturnsErrorResult()
    {
        var result = await new FabricSemanticModelTools(new StubService())
            .QuerySemanticModel("EVALUATE T", cancellationToken: TestContext.Current.CancellationToken);

        result.IsError.Should().BeTrue();
    }

    [Fact]
    public async Task ListSemanticModels_WithWorkspaceId_PassesItThrough()
    {
        var service = new StubService { ListDatasetsResponse = new() { Success = true, FormattedText = "x" } };

        await new FabricSemanticModelTools(service).ListSemanticModels("ws-5", TestContext.Current.CancellationToken);

        service.LastWorkspaceId.Should().Be("ws-5");
    }

    private sealed class StubService : IFabricSemanticModelService
    {
        public FabricResponse<List<WorkspaceInfo>>? WorkspacesResponse { get; init; }
        public Exception? Failure { get; init; }
        public string? LastWorkspaceId { get; private set; }

        public object?[] LastArguments { get; private set; } = [];

        private Task<T> Reply<T>(T? response, string? workspaceId, params object?[] arguments) where T : class
        {
            LastWorkspaceId = workspaceId;
            LastArguments = [.. arguments, workspaceId];
            if (Failure is not null)
            {
                return Task.FromException<T>(Failure);
            }

            return response is null ? throw new InvalidOperationException("not configured") : Task.FromResult(response);
        }
        public FabricResponse<QueryResult>? QueryResponse { get; init; }
        public FabricResponse<SemanticModelMetadata>? MetadataResponse { get; init; }
        public FabricResponse<List<DatasetInfo>>? ListDatasetsResponse { get; init; }
        public FabricResponse<DatasetInfo>? DatasetDetailsResponse { get; init; }
        public FabricResponse<List<DataSourceInfo>>? DatasourcesResponse { get; init; }
        public FabricResponse<List<DatasetParameter>>? ParametersResponse { get; init; }
        public FabricResponse<List<DatasetRefresh>>? RefreshHistoryResponse { get; init; }
        public FabricResponse<List<DatasetUserAccess>>? DatasetUsersResponse { get; init; }
        public FabricResponse<AggregationResult>? AggregationResponse { get; init; }
        public FabricResponse<DistinctValuesResult>? DistinctValuesResponse { get; init; }

        public static StubService ForTextTools(bool success, string? formattedText)
        {
            FabricResponse<T> Response<T>() where T : class
                => new() { Success = success, FormattedText = formattedText!, Error = "boom" };

            return new StubService
            {
                ListDatasetsResponse = Response<List<DatasetInfo>>(),
                DatasetDetailsResponse = Response<DatasetInfo>(),
                DatasourcesResponse = Response<List<DataSourceInfo>>(),
                ParametersResponse = Response<List<DatasetParameter>>(),
                RefreshHistoryResponse = Response<List<DatasetRefresh>>(),
                DatasetUsersResponse = Response<List<DatasetUserAccess>>(),
                AggregationResponse = Response<AggregationResult>(),
                WorkspacesResponse = Response<List<WorkspaceInfo>>()
            };
        }

        public Task<FabricResponse<QueryResult>> ExecuteDAXQueryAsync(string daxQuery, string? datasetId = null, string? workspaceId = null, CancellationToken cancellationToken = default)
            => Reply(QueryResponse, workspaceId, daxQuery, datasetId);

        public Task<FabricResponse<SemanticModelMetadata>> GetSemanticModelMetadataAsync(string? datasetId = null, string? workspaceId = null, CancellationToken cancellationToken = default)
            => Reply(MetadataResponse, workspaceId, datasetId);

        public Task<FabricResponse<List<DatasetInfo>>> ListDatasetsAsync(string? workspaceId = null, CancellationToken cancellationToken = default)
            => Reply(ListDatasetsResponse, workspaceId);

        public Task<FabricResponse<DatasetInfo>> GetDatasetDetailsAsync(string? datasetId = null, string? workspaceId = null, CancellationToken cancellationToken = default)
            => Reply(DatasetDetailsResponse, workspaceId, datasetId);

        public Task<FabricResponse<List<DataSourceInfo>>> GetDatasourcesAsync(string? datasetId = null, string? workspaceId = null, CancellationToken cancellationToken = default)
            => Reply(DatasourcesResponse, workspaceId, datasetId);

        public Task<FabricResponse<List<DatasetParameter>>> GetDatasetParametersAsync(string? datasetId = null, string? workspaceId = null, CancellationToken cancellationToken = default)
            => Reply(ParametersResponse, workspaceId, datasetId);

        public Task<FabricResponse<List<DatasetRefresh>>> GetRefreshHistoryAsync(string? datasetId = null, string? workspaceId = null, int? top = null, CancellationToken cancellationToken = default)
            => Reply(RefreshHistoryResponse, workspaceId, datasetId, top);

        public Task<FabricResponse<List<DatasetUserAccess>>> GetDatasetUsersAsync(string? datasetId = null, string? workspaceId = null, CancellationToken cancellationToken = default)
            => Reply(DatasetUsersResponse, workspaceId, datasetId);

        public Task<FabricResponse<AggregationResult>> AggregateDataAsync(string tableName, string columnName, string aggregationFunction, string? datasetId = null, string? workspaceId = null, CancellationToken cancellationToken = default)
            => Reply(AggregationResponse, workspaceId, tableName, columnName, aggregationFunction, datasetId);

        public Task<FabricResponse<DistinctValuesResult>> GetDistinctValuesAsync(string tableName, string columnName, string? datasetId = null, string? workspaceId = null, CancellationToken cancellationToken = default)
            => Reply(DistinctValuesResponse, workspaceId, tableName, columnName, datasetId);

        public Task<FabricResponse<List<WorkspaceInfo>>> ListWorkspacesAsync(CancellationToken cancellationToken = default)
            => Reply(WorkspacesResponse, null);
    }
}