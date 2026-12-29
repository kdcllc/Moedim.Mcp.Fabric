using System.ComponentModel;
using System.Text.Json;
using Moedim.Mcp.Fabric.Models;
using Moedim.Mcp.Fabric.Services;
using Moedim.Mcp.Fabric.Services.Query;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Moedim.Mcp.Fabric.Tools;

/// <summary>
/// Tools for accessing Microsoft Fabric Semantic Models via DAX queries.
/// </summary>
[McpServerToolType]
public class FabricSemanticModelTools(IFabricSemanticModelService fabricService)
{
    private readonly IFabricSemanticModelService _fabricService = fabricService ?? throw new ArgumentNullException(nameof(fabricService));

    /// <summary>
    /// Executes a DAX query against a semantic model.
    /// </summary>
    [McpServerTool(Name = "query_semantic_model", Title = "Query semantic model",
        ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(QueryResult))]
    [Description("Executes a DAX query against a Microsoft Fabric semantic model and returns the results")]
    public Task<CallToolResult> QuerySemanticModel(
        [Description("The DAX query to execute against the semantic model")] string daxQuery,
        [Description("Optional dataset ID. If not provided, uses the default dataset")] string? datasetId = null,
        [Description("Optional workspace ID. If not provided, uses the configured workspace")] string? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        return ToStructuredResultAsync(
            () => _fabricService.ExecuteDAXQueryAsync(daxQuery, datasetId, workspaceId, cancellationToken),
            "Query executed successfully");
    }

    /// <summary>
    /// Lists all semantic models (datasets) in the configured Fabric workspace.
    /// </summary>
    [McpServerTool(Name = "list_semantic_models", Title = "List semantic models",
        ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Lists all available semantic models (datasets) in the Microsoft Fabric workspace")]
    public Task<CallToolResult> ListSemanticModels(
        [Description("Optional workspace ID. If not provided, uses the configured workspace")] string? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        return ToTextResultAsync(
            () => _fabricService.ListDatasetsAsync(workspaceId, cancellationToken),
            "No datasets found");
    }

    /// <summary>
    /// Gets the metadata (tables, columns, measures and relationships) for a semantic model.
    /// </summary>
    [McpServerTool(Name = "get_semantic_model_metadata", Title = "Get semantic model metadata",
        ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(SemanticModelMetadata))]
    [Description("Retrieves the tables, columns, measures and relationships of a Microsoft Fabric semantic model (use when user asks for fields or schema)")]
    public Task<CallToolResult> GetSemanticModelMetadata(
        [Description("Optional dataset ID. If not provided, uses the default dataset")] string? datasetId = null,
        [Description("Optional workspace ID. If not provided, uses the configured workspace")] string? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        return ToStructuredResultAsync(
            () => _fabricService.GetSemanticModelMetadataAsync(datasetId, workspaceId, cancellationToken),
            "No metadata found");
    }

    /// <summary>
    /// Gets detailed information about a specific dataset.
    /// </summary>
    [McpServerTool(Name = "get_dataset_details", Title = "Get dataset details",
        ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Retrieves full dataset info (name, URL, owner, created, storage, refresh, security, scale-out); use when asked for all info about a dataset")]
    public Task<CallToolResult> GetDatasetDetails(
        [Description("Optional dataset ID. If not provided, uses the default dataset")] string? datasetId = null,
        [Description("Optional workspace ID. If not provided, uses the configured workspace")] string? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        return ToTextResultAsync(
            () => _fabricService.GetDatasetDetailsAsync(datasetId, workspaceId, cancellationToken),
            "No details found");
    }

    /// <summary>
    /// Gets datasources configured for a dataset.
    /// </summary>
    [McpServerTool(Name = "get_dataset_datasources", Title = "Get dataset datasources",
        ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Lists all datasources configured for a Microsoft Fabric dataset")]
    public Task<CallToolResult> GetDatasetDatasources(
        [Description("Optional dataset ID. If not provided, uses the default dataset")] string? datasetId = null,
        [Description("Optional workspace ID. If not provided, uses the configured workspace")] string? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        return ToTextResultAsync(
            () => _fabricService.GetDatasourcesAsync(datasetId, workspaceId, cancellationToken),
            "No datasources found");
    }

    /// <summary>
    /// Gets parameters defined for a dataset.
    /// </summary>
    [McpServerTool(Name = "get_dataset_parameters", Title = "Get dataset parameters",
        ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Lists mashup parameters defined for a Microsoft Fabric dataset")]
    public Task<CallToolResult> GetDatasetParameters(
        [Description("Optional dataset ID. If not provided, uses the default dataset")] string? datasetId = null,
        [Description("Optional workspace ID. If not provided, uses the configured workspace")] string? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        return ToTextResultAsync(
            () => _fabricService.GetDatasetParametersAsync(datasetId, workspaceId, cancellationToken),
            "No parameters found");
    }

    /// <summary>
    /// Gets refresh history entries for a dataset.
    /// </summary>
    [McpServerTool(Name = "get_dataset_refresh_history", Title = "Get dataset refresh history",
        ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Retrieves refresh history entries for a Microsoft Fabric dataset")]
    public Task<CallToolResult> GetDatasetRefreshHistory(
        [Description("Optional dataset ID. If not provided, uses the default dataset")] string? datasetId = null,
        [Description("Optional workspace ID. If not provided, uses the configured workspace")] string? workspaceId = null,
        [Description("Optional number of entries to return (default API limit applies)")] int? top = null,
        CancellationToken cancellationToken = default)
    {
        return ToTextResultAsync(
            () => _fabricService.GetRefreshHistoryAsync(datasetId, workspaceId: workspaceId, top: top, cancellationToken: cancellationToken),
            "No refresh history found");
    }

    /// <summary>
    /// Gets users and principals who have access to a dataset.
    /// </summary>
    [McpServerTool(Name = "get_dataset_users", Title = "Get dataset users",
        ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Lists principals that have access to a Microsoft Fabric dataset")]
    public Task<CallToolResult> GetDatasetUsers(
        [Description("Optional dataset ID. If not provided, uses the default dataset")] string? datasetId = null,
        [Description("Optional workspace ID. If not provided, uses the configured workspace")] string? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        return ToTextResultAsync(
            () => _fabricService.GetDatasetUsersAsync(datasetId, workspaceId, cancellationToken),
            "No users found");
    }

    /// <summary>
    /// Performs an aggregation operation on a column.
    /// </summary>
    [McpServerTool(Name = "aggregate_data", Title = "Aggregate data",
        ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Performs an aggregation operation (SUM, AVG, COUNT, MIN, MAX) on a column in a semantic model table")]
    public Task<CallToolResult> AggregateData(
        [Description("The name of the table containing the column")] string tableName,
        [Description("The name of the column to aggregate")] string columnName,
        [Description("The aggregation function to apply (SUM, AVG, COUNT, MIN, MAX)")] string aggregationFunction,
        [Description("Optional dataset ID. If not provided, uses the default dataset")] string? datasetId = null,
        [Description("Optional workspace ID. If not provided, uses the configured workspace")] string? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        return ToTextResultAsync(
            () => _fabricService.AggregateDataAsync(tableName, columnName, aggregationFunction, datasetId, workspaceId, cancellationToken),
            "Aggregation completed");
    }

    /// <summary>
    /// Gets distinct values from a column.
    /// </summary>
    [McpServerTool(Name = "get_distinct_values", Title = "Get distinct values",
        ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DistinctValuesResult))]
    [Description("Retrieves all distinct (unique) values from a specified column in a semantic model table")]
    public Task<CallToolResult> GetDistinctValues(
        [Description("The name of the table containing the column")] string tableName,
        [Description("The name of the column to get distinct values from")] string columnName,
        [Description("Optional dataset ID. If not provided, uses the default dataset")] string? datasetId = null,
        [Description("Optional workspace ID. If not provided, uses the configured workspace")] string? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        return ToStructuredResultAsync(
            () => _fabricService.GetDistinctValuesAsync(tableName, columnName, datasetId, workspaceId, cancellationToken),
            "No distinct values found");
    }

    /// <summary>
    /// Lists the Fabric workspaces available to the signed-in identity.
    /// </summary>
    [McpServerTool(Name = "list_workspaces", Title = "List workspaces",
        ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Lists the Microsoft Fabric workspaces that the signed-in identity can access")]
    public Task<CallToolResult> ListWorkspaces(CancellationToken cancellationToken = default)
    {
        return ToTextResultAsync(
            () => _fabricService.ListWorkspacesAsync(cancellationToken),
            "No workspaces found");
    }

    private static async Task<CallToolResult> ToStructuredResultAsync<T>(
        Func<Task<FabricResponse<T>>> operation,
        string fallbackText)
        where T : class
    {
        try
        {
            var result = await operation().ConfigureAwait(false);
            if (!result.Success)
            {
                return ErrorResult(result.Error);
            }

            return new CallToolResult
            {
                Content = [new TextContentBlock { Text = TextOrFallback(result.FormattedText, fallbackText) }],
                StructuredContent = result.Data is null
                    ? null
                    : JsonSerializer.SerializeToElement(result.Data, McpJsonUtilities.DefaultOptions)
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ErrorResult(DaxErrorSanitizer.Sanitize(ex.Message));
        }
    }

    private static async Task<CallToolResult> ToTextResultAsync<T>(
        Func<Task<FabricResponse<T>>> operation,
        string fallbackText)
        where T : class
    {
        try
        {
            var result = await operation().ConfigureAwait(false);
            return result.Success
                ? new CallToolResult
                {
                    IsError = false,
                    Content = [new TextContentBlock { Text = TextOrFallback(result.FormattedText, fallbackText) }]
                }
                : ErrorResult(result.Error);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ErrorResult(DaxErrorSanitizer.Sanitize(ex.Message));
        }
    }

    private static string TextOrFallback(string? text, string fallbackText)
        => string.IsNullOrEmpty(text) ? fallbackText : text;

    private static CallToolResult ErrorResult(string? error)
        => new() { IsError = true, Content = [new TextContentBlock { Text = $"Error: {error}" }] };
}
