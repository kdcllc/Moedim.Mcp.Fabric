using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Moedim.Mcp.Fabric.Configuration;
using Moedim.Mcp.Fabric.Models;
using Moedim.Mcp.Fabric.Services.Http;
using Moedim.Mcp.Fabric.Services.Query;
using Microsoft.Extensions.Options;

namespace Moedim.Mcp.Fabric.Services;

/// <summary>
/// Service for querying Fabric Semantic Models via REST API.
/// Handles DAX query execution, metadata retrieval, and data aggregation.
/// Authentication is applied by the HTTP client handlers.
/// </summary>
public partial class FabricSemanticModelService : IFabricSemanticModelService
{
    private const int MetadataRowLimit = 100000;
    private const int MaxWorkspacePages = 20;
    private const string NoDatasetError = "Dataset ID not provided and no default dataset configured";
    private const string InfoViewHint =
        "INFO.VIEW needs Build permission on the semantic model and the \"Dataset Execute Queries REST API\" tenant setting.";
    private const string JsonEndpointHint = "Hint: set Fabric:QueryEndpoint=Json for Push or legacy models.";
    private const string FabricConsentError =
        "Fabric API access was not granted for this user. An administrator must grant consent for the Fabric API delegated permission (see AppRegistrationSetup.md).";

    private readonly FabricOptions _options;
    private readonly string _apiBaseUrl;
    private readonly string _fabricApiBaseUrl;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IDaxQueryExecutor _queryExecutor;

    /// <summary>
    /// Initializes a new instance of the FabricSemanticModelService.
    /// </summary>
    /// <param name="httpClientFactory">Factory for creating HTTP clients</param>
    /// <param name="options">Fabric configuration options</param>
    /// <param name="queryExecutor">Executor for the configured query endpoint</param>
    public FabricSemanticModelService(
        IHttpClientFactory httpClientFactory,
        IOptions<FabricOptions> options,
        IDaxQueryExecutor queryExecutor)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(queryExecutor);

        _httpClientFactory = httpClientFactory;
        _queryExecutor = queryExecutor;
        _options = options.Value;

        // Absolute URLs built from options, as in the query executors, so the base path is never dropped.
        _apiBaseUrl = _options.ApiBaseUrl.TrimEnd('/');
        _fabricApiBaseUrl = _options.FabricApiBaseUrl.TrimEnd('/');
    }

    /// <summary>
    /// Executes a DAX query against a semantic model.
    /// </summary>
    public async Task<FabricResponse<QueryResult>> ExecuteDAXQueryAsync(
        string daxQuery,
        string? datasetId = null,
        string? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (TargetError(datasetId, workspaceId, out var id) is { } invalid)
                return Fail<QueryResult>(invalid);

            var execution = await RunQueryAsync(daxQuery, id, workspaceId, _options.MaxRows, cancellationToken);
            if (execution.Result is not { } result)
                return Fail<QueryResult>($"Query execution failed: {execution.Error}");

            var text = QueryResultFormatter.Format(result, _options.MaxCellLength);

            return Ok(SanitizeResult(result, text), text);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fail<QueryResult>($"Exception executing DAX query: {Sanitize(ex.Message)}");
        }
    }

    /// <summary>
    /// Gets metadata for a semantic model.
    /// </summary>
    public async Task<FabricResponse<SemanticModelMetadata>> GetSemanticModelMetadataAsync(
        string? datasetId = null,
        string? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (TargetError(datasetId, workspaceId, out var id) is { } invalid)
                return Fail<SemanticModelMetadata>(invalid);

            string? infoViewError = null;
            if (_options.QueryEndpoint == FabricQueryEndpoint.Arrow)
            {
                var (metadata, error) = await GetInfoViewMetadataAsync(id, workspaceId, cancellationToken);
                if (metadata is not null)
                    return Ok(SanitizeMetadata(metadata), FormatMetadata(metadata));

                infoViewError = error;
            }

            var url = $"{GroupUrl(workspaceId)}/datasets/{Uri.EscapeDataString(id)}/tables";
            var (json, tablesError) = await GetStringAsync(FabricHttpClientNames.PowerBi, url, cancellationToken);
            if (json is null)
            {
                return Fail<SemanticModelMetadata>(infoViewError is null
                    ? $"Failed to get metadata: {tablesError}"
                    : $"Failed to get metadata. INFO.VIEW query failed: {infoViewError}\nPush tables endpoint failed: {tablesError}\n{InfoViewHint}");
            }

            var pushMetadata = new SemanticModelMetadata
            {
                Id = id,
                Tables = ParseTableMetadata(json),
                Source = "PushTables"
            };

            return Ok(SanitizeMetadata(pushMetadata), FormatMetadata(pushMetadata));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fail<SemanticModelMetadata>($"Exception getting metadata: {Sanitize(ex.Message)}");
        }
    }

    /// <summary>
    /// Lists all datasets in the workspace.
    /// </summary>
    public async Task<FabricResponse<List<DatasetInfo>>> ListDatasetsAsync(
        string? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (ResourceIds.WorkspaceError(workspaceId ?? _options.WorkspaceId) is { } invalid)
                return Fail<List<DatasetInfo>>(invalid);

            var url = $"{GroupUrl(workspaceId)}/datasets";
            var (json, error) = await GetStringAsync(FabricHttpClientNames.PowerBi, url, cancellationToken);
            if (json is null)
                return Fail<List<DatasetInfo>>($"Failed to list datasets: {error}");

            var data = ParseDatasets(json);

            return Ok(data, FormatDatasets(data));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fail<List<DatasetInfo>>($"Exception listing datasets: {Sanitize(ex.Message)}");
        }
    }

    /// <summary>
    /// Gets detailed information about a specific dataset.
    /// </summary>
    public async Task<FabricResponse<DatasetInfo>> GetDatasetDetailsAsync(
        string? datasetId = null,
        string? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (TargetError(datasetId, workspaceId, out var id) is { } invalid)
                return Fail<DatasetInfo>(invalid);

            var url = $"{GroupUrl(workspaceId)}/datasets/{Uri.EscapeDataString(id)}";
            var (json, error) = await GetStringAsync(FabricHttpClientNames.PowerBi, url, cancellationToken);
            if (json is null)
                return Fail<DatasetInfo>($"Failed to get dataset details: {error}");

            var data = ParseDatasetDetails(json);

            return Ok(data, FormatDatasetDetails(data));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fail<DatasetInfo>($"Exception getting dataset details: {Sanitize(ex.Message)}");
        }
    }

    /// <summary>
    /// Gets datasources configured for a dataset.
    /// </summary>
    public async Task<FabricResponse<List<DataSourceInfo>>> GetDatasourcesAsync(
        string? datasetId = null,
        string? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (TargetError(datasetId, workspaceId, out var id) is { } invalid)
                return Fail<List<DataSourceInfo>>(invalid);

            var url = $"{GroupUrl(workspaceId)}/datasets/{Uri.EscapeDataString(id)}/datasources";
            var (json, error) = await GetStringAsync(FabricHttpClientNames.PowerBi, url, cancellationToken);
            if (json is null)
                return Fail<List<DataSourceInfo>>($"Failed to get datasources: {error}");

            var data = ParseDatasources(json);

            return Ok(data, FormatDatasources(data));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fail<List<DataSourceInfo>>($"Exception getting datasources: {Sanitize(ex.Message)}");
        }
    }

    /// <summary>
    /// Gets parameters defined for a dataset.
    /// </summary>
    public async Task<FabricResponse<List<DatasetParameter>>> GetDatasetParametersAsync(
        string? datasetId = null,
        string? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (TargetError(datasetId, workspaceId, out var id) is { } invalid)
                return Fail<List<DatasetParameter>>(invalid);

            var url = $"{GroupUrl(workspaceId)}/datasets/{Uri.EscapeDataString(id)}/parameters";
            var (json, error) = await GetStringAsync(FabricHttpClientNames.PowerBi, url, cancellationToken);
            if (json is null)
                return Fail<List<DatasetParameter>>($"Failed to get parameters: {error}");

            var data = ParseDatasetParameters(json);

            return Ok(data, FormatDatasetParameters(data));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fail<List<DatasetParameter>>($"Exception getting parameters: {Sanitize(ex.Message)}");
        }
    }

    /// <summary>
    /// Gets refresh history entries for a dataset.
    /// </summary>
    public async Task<FabricResponse<List<DatasetRefresh>>> GetRefreshHistoryAsync(
        string? datasetId = null,
        string? workspaceId = null,
        int? top = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (TargetError(datasetId, workspaceId, out var id) is { } invalid)
                return Fail<List<DatasetRefresh>>(invalid);

            var url = $"{GroupUrl(workspaceId)}/datasets/{Uri.EscapeDataString(id)}/refreshes";
            if (top.HasValue)
            {
                url += $"?$top={top.Value}";
            }

            var (json, error) = await GetStringAsync(FabricHttpClientNames.PowerBi, url, cancellationToken);
            if (json is null)
                return Fail<List<DatasetRefresh>>($"Failed to get refresh history: {error}");

            var data = ParseRefreshHistory(json);

            return Ok(data, FormatRefreshHistory(data));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fail<List<DatasetRefresh>>($"Exception getting refresh history: {Sanitize(ex.Message)}");
        }
    }

    /// <summary>
    /// Gets users and principals who have access to a dataset.
    /// </summary>
    public async Task<FabricResponse<List<DatasetUserAccess>>> GetDatasetUsersAsync(
        string? datasetId = null,
        string? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (TargetError(datasetId, workspaceId, out var id) is { } invalid)
                return Fail<List<DatasetUserAccess>>(invalid);

            var url = $"{GroupUrl(workspaceId)}/datasets/{Uri.EscapeDataString(id)}/users";
            var (json, error) = await GetStringAsync(FabricHttpClientNames.PowerBi, url, cancellationToken);
            if (json is null)
                return Fail<List<DatasetUserAccess>>($"Failed to get dataset users: {error}");

            var data = ParseDatasetUsers(json);

            return Ok(data, FormatDatasetUsers(data));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fail<List<DatasetUserAccess>>($"Exception getting dataset users: {Sanitize(ex.Message)}");
        }
    }

    /// <summary>
    /// Performs an aggregation on a column.
    /// </summary>
    public async Task<FabricResponse<AggregationResult>> AggregateDataAsync(
        string tableName,
        string columnName,
        string aggregationFunction,
        string? datasetId = null,
        string? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var function = aggregationFunction.ToUpperInvariant();
            var daxQuery = function switch
            {
                "SUM" => $"EVALUATE ROW(\"Total\", SUM({DaxIdentifier.Column(tableName, columnName)}))",
                "COUNT" => $"EVALUATE ROW(\"Count\", COUNT({DaxIdentifier.Column(tableName, columnName)}))",
                "AVERAGE" or "AVG" => $"EVALUATE ROW(\"Average\", AVERAGE({DaxIdentifier.Column(tableName, columnName)}))",
                "MIN" => $"EVALUATE ROW(\"Min\", MIN({DaxIdentifier.Column(tableName, columnName)}))",
                "MAX" => $"EVALUATE ROW(\"Max\", MAX({DaxIdentifier.Column(tableName, columnName)}))",
                _ => null
            };

            if (daxQuery is null)
            {
                return Fail<AggregationResult>(Sanitize(
                    $"Unsupported aggregation function: {aggregationFunction}. Valid functions: SUM, COUNT, AVERAGE, AVG, MIN, MAX"));
            }

            var queryResponse = await ExecuteDAXQueryAsync(daxQuery, datasetId, workspaceId, cancellationToken);

            if (!queryResponse.Success || queryResponse.Data is not { Rows.Count: > 0 } data)
                return Fail<AggregationResult>(queryResponse.Error ?? "No results from aggregation");

            // Aggregation returns a single value
            var value = data.Rows[0].Values.FirstOrDefault();
            var text = $"{function}({tableName}.{columnName}) = {QueryResultFormatter.Cell(value, _options.MaxCellLength)}";

            return Ok(
                new AggregationResult
                {
                    TableName = tableName,
                    ColumnName = columnName,
                    AggregationFunction = function,
                    Result = value,
                    FormattedText = text
                },
                text);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fail<AggregationResult>($"Exception during aggregation: {Sanitize(ex.Message)}");
        }
    }

    /// <summary>
    /// Gets distinct values from a column.
    /// </summary>
    public async Task<FabricResponse<DistinctValuesResult>> GetDistinctValuesAsync(
        string tableName,
        string columnName,
        string? datasetId = null,
        string? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var daxQuery = $"EVALUATE DISTINCT({DaxIdentifier.Column(tableName, columnName)})";
            var queryResponse = await ExecuteDAXQueryAsync(daxQuery, datasetId, workspaceId, cancellationToken);

            if (!queryResponse.Success || queryResponse.Data is not { } data)
                return Fail<DistinctValuesResult>(queryResponse.Error ?? "Failed to get distinct values");

            var values = data.Rows.SelectMany(row => row.Values).ToList();
            var text = QueryResultFormatter.FormatValues(
                $"{tableName}.{columnName}", values, data.Truncated, _options.MaxCellLength);

            return Ok(
                new DistinctValuesResult
                {
                    TableName = Clean(tableName),
                    ColumnName = Clean(columnName),
                    Values = values.Select(value => value is string s ? Cell(s) : value).ToList(),
                    FormattedText = text,
                    Truncated = data.Truncated,
                    RowLimit = data.RowLimit
                },
                text);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fail<DistinctValuesResult>($"Exception getting distinct values: {Sanitize(ex.Message)}");
        }
    }

    /// <summary>
    /// Lists the workspaces visible to the signed-in identity.
    /// </summary>
    public async Task<FabricResponse<List<WorkspaceInfo>>> ListWorkspacesAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            var workspaces = new List<WorkspaceInfo>();
            var url = $"{_fabricApiBaseUrl}/workspaces";

            for (var page = 0; page < MaxWorkspacePages && url is not null; page++)
            {
                var (json, error) = await GetStringAsync(FabricHttpClientNames.FabricCore, url, cancellationToken);
                if (json is null)
                    return Fail<List<WorkspaceInfo>>($"Failed to list workspaces: {error}");

                url = ParseWorkspacePage(json, workspaces);
            }

            var text = FormatWorkspaces(workspaces);
            if (url is not null)
                text += $"\n[truncated: stopped after {MaxWorkspacePages} pages]";

            return Ok(workspaces.Select(SanitizeWorkspace).ToList(), text);
        }
        catch (Exception ex) when (IsConsentRequired(ex))
        {
            return Fail<List<WorkspaceInfo>>(FabricConsentError);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fail<List<WorkspaceInfo>>($"Exception listing workspaces: {Sanitize(ex.Message)}");
        }
    }

    // Private helper methods

    private static FabricResponse<T> Ok<T>(T data, string formattedText)
        where T : class
        => new() { Success = true, Data = data, FormattedText = formattedText };

    // Callers sanitize any service or exception text before composing the message.
    private static FabricResponse<T> Fail<T>(string error)
        where T : class
        => new() { Success = false, Error = error };

    private static string Sanitize(string raw) => DaxErrorSanitizer.Sanitize(raw);

    // Returns why the target cannot be requested, or null. An empty configured default counts as not configured.
    private string? TargetError(string? datasetId, string? workspaceId, out string id)
    {
        id = datasetId ?? _options.DefaultDatasetId ?? string.Empty;
        if (datasetId is null && id.Length == 0)
            return NoDatasetError;

        return ResourceIds.Error(workspaceId ?? _options.WorkspaceId, id);
    }

    // Matched by type name, so only an interaction/consent failure is reported as missing consent.
    private static bool IsConsentRequired(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            if (exception.GetType().Name == "MsalUiRequiredException")
                return true;
        }

        return false;
    }

    private string GroupUrl(string? workspaceId) => $"{_apiBaseUrl}/groups/{Uri.EscapeDataString(workspaceId ?? _options.WorkspaceId)}";

    private async Task<(string? Json, string? Error)> GetStringAsync(
        string clientName,
        string url,
        CancellationToken cancellationToken)
    {
        try
        {
            var client = _httpClientFactory.CreateClient(clientName);
            using var response = await client.GetAsync(url, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (response.IsSuccessStatusCode)
                return (body, null);

            return (null, string.IsNullOrWhiteSpace(body)
                ? response.StatusCode.ToString()
                : $"{response.StatusCode} - {Sanitize(body)}");
        }
        // Only the Fabric audience needs its own consent; ListWorkspacesAsync reports that case itself.
        catch (Exception ex) when (ex is not OperationCanceledException
            && !(clientName == FabricHttpClientNames.FabricCore && IsConsentRequired(ex)))
        {
            return (null, Sanitize(ex.Message));
        }
    }

    private async Task<(QueryResult? Result, string? Error)> RunQueryAsync(
        string daxQuery,
        string datasetId,
        string? workspaceId,
        int rowLimit,
        CancellationToken cancellationToken)
    {
        var execution = await _queryExecutor.ExecuteAsync(
            new DaxExecutionRequest(workspaceId ?? _options.WorkspaceId, datasetId, daxQuery, rowLimit),
            cancellationToken);

        if (execution.Success)
            return (execution.Result ?? new QueryResult { RowLimit = rowLimit }, null);

        var error = Sanitize(execution.Error ?? string.Empty);
        if (execution.StatusCode is { } status && status is < 200 or >= 300)
            error = $"{(HttpStatusCode)status} - {error}";

        if (_options.QueryEndpoint == FabricQueryEndpoint.Arrow && UnsupportedModelPattern().IsMatch(error))
            error = $"{error}\n{JsonEndpointHint}";

        return (null, error);
    }

    [GeneratedRegex(
        @"\b1103\b|compatibility level|^(?=.*(not supported|unsupported))(?=.*\b(push|csv)\b)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex UnsupportedModelPattern();

    private async Task<(SemanticModelMetadata? Metadata, string? Error)> GetInfoViewMetadataAsync(
        string datasetId,
        string? workspaceId,
        CancellationToken cancellationToken)
    {
        var metadata = new SemanticModelMetadata { Id = datasetId, Source = "InfoView" };

        async Task<(List<Dictionary<string, object?>>? Rows, string? Error)> ReadAsync(string view)
        {
            var (result, error) = await RunQueryAsync(
                $"EVALUATE {view}()", datasetId, workspaceId, MetadataRowLimit, cancellationToken);

            if (result is null)
                return (null, error);

            if (result.Truncated)
                metadata.Warnings.Add($"{view} was truncated at {MetadataRowLimit} rows");

            return (result.Rows.Select(NormalizeRow).ToList(), null);
        }

        async Task<List<Dictionary<string, object?>>> ReadOptionalAsync(string view)
        {
            var (rows, error) = await ReadAsync(view);
            if (rows is null)
                metadata.Warnings.Add($"{view} failed: {error}");

            return rows ?? [];
        }

        var (tableRows, tablesError) = await ReadAsync("INFO.VIEW.TABLES");
        if (tableRows is null)
            return (null, tablesError);

        metadata.Tables = tableRows
            .Select(row => new TableMetadata
            {
                Name = Text(row, "Name"),
                Description = Text(row, "Description"),
                IsHidden = Flag(row, "IsHidden")
            })
            .ToList();

        foreach (var row in await ReadOptionalAsync("INFO.VIEW.COLUMNS"))
        {
            var tableName = Text(row, "Table");
            metadata.Tables
                .Find(t => string.Equals(t.Name, tableName, StringComparison.OrdinalIgnoreCase))
                ?.Columns.Add(new ColumnMetadata
                {
                    Name = Text(row, "Name"),
                    DataType = Text(row, "DataType"),
                    Description = Text(row, "Description"),
                    IsHidden = Flag(row, "IsHidden")
                });
        }

        metadata.Measures = (await ReadOptionalAsync("INFO.VIEW.MEASURES"))
            .Select(row => new MeasureMetadata
            {
                Name = Text(row, "Name"),
                TableName = Text(row, "Table"),
                Description = Text(row, "Description"),
                DataType = Text(row, "DataType"),
                FormatString = Text(row, "FormatString"),
                DisplayFolder = Text(row, "DisplayFolder"),
                Expression = Text(row, "Expression")
            })
            .ToList();

        metadata.Relationships = (await ReadOptionalAsync("INFO.VIEW.RELATIONSHIPS"))
            .Select(row => new RelationshipMetadata
            {
                FromTable = Text(row, "FromTable"),
                FromColumn = Text(row, "FromColumn"),
                ToTable = Text(row, "ToTable"),
                ToColumn = Text(row, "ToColumn"),
                IsActive = Flag(row, "IsActive"),
                CrossFilteringBehavior = Text(row, "CrossFilteringBehavior"),
                Cardinality = Text(row, "FromCardinality") is { } from && Text(row, "ToCardinality") is { } to
                    ? $"{from}:{to}"
                    : null
            })
            .ToList();

        return (metadata, null);
    }

    // Column names arrive as "[Name]" or "Table[Name]"; key them by the bare name.
    private static Dictionary<string, object?> NormalizeRow(Dictionary<string, object?> row)
    {
        var normalized = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in row)
        {
            var open = key.IndexOf('[', StringComparison.Ordinal);
            normalized[open >= 0 && key.EndsWith(']') ? key[(open + 1)..^1] : key] = value;
        }

        return normalized;
    }

    private static string? Text(Dictionary<string, object?> row, string name)
        => row.GetValueOrDefault(name)?.ToString() is { Length: > 0 } text ? text : null;

    private static bool Flag(Dictionary<string, object?> row, string name)
        => bool.TryParse(Text(row, name), out var flag) && flag;

    private static string? JsonText(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? text
            : null;

    private string? ParseWorkspacePage(string json, List<WorkspaceInfo> workspaces)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        foreach (var item in root.GetProperty("value").EnumerateArray())
        {
            workspaces.Add(new WorkspaceInfo
            {
                Id = JsonText(item, "id"),
                Name = JsonText(item, "displayName"),
                Description = JsonText(item, "description"),
                Type = JsonText(item, "type"),
                CapacityId = JsonText(item, "capacityId")
            });
        }

        // The bearer token follows the request, so a continuation URI is only used on the configured host.
        var baseUri = new Uri(_fabricApiBaseUrl);
        if (Uri.TryCreate(JsonText(root, "continuationUri"), UriKind.Absolute, out var next)
            && next.Scheme == baseUri.Scheme
            && next.Authority == baseUri.Authority)
        {
            return next.AbsoluteUri;
        }

        return JsonText(root, "continuationToken") is { } token
            ? $"{_fabricApiBaseUrl}/workspaces?continuationToken={Uri.EscapeDataString(Uri.UnescapeDataString(token))}"
            : null;
    }

    private List<TableMetadata> ParseTableMetadata(string json)
    {
        var tables = new List<TableMetadata>();
        try
        {
            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                var root = doc.RootElement;
                if (root.TryGetProperty("value", out var value) && value.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var tableItem in value.EnumerateArray())
                    {
                        var table = new TableMetadata();
                        if (tableItem.TryGetProperty("name", out var name))
                            table.Name = name.GetString();
                        if (tableItem.TryGetProperty("displayName", out var displayName))
                            table.DisplayName = displayName.GetString();

                        if (tableItem.TryGetProperty("columns", out var columns) && columns.ValueKind == System.Text.Json.JsonValueKind.Array)
                        {
                            foreach (var col in columns.EnumerateArray())
                            {
                                var column = new ColumnMetadata();
                                if (col.TryGetProperty("name", out var colName))
                                    column.Name = colName.GetString();
                                if (col.TryGetProperty("displayName", out var colDisplayName))
                                    column.DisplayName = colDisplayName.GetString();
                                if (col.TryGetProperty("dataType", out var dataType))
                                    column.DataType = dataType.GetString();

                                table.Columns.Add(column);
                            }
                        }
                        tables.Add(table);
                    }
                }
            }
        }
        catch
        {
            // Parse error
        }
        return tables;
    }

    private List<DatasetInfo> ParseDatasets(string json)
    {
        var datasets = new List<DatasetInfo>();
        try
        {
            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                var root = doc.RootElement;
                if (root.TryGetProperty("value", out var value) && value.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var dsItem in value.EnumerateArray())
                    {
                        var dataset = new DatasetInfo();
                        if (dsItem.TryGetProperty("id", out var id))
                            dataset.Id = id.GetString();
                        if (dsItem.TryGetProperty("name", out var name))
                            dataset.Name = name.GetString();
                        if (dsItem.TryGetProperty("webUrl", out var webUrl))
                            dataset.WebUrl = webUrl.GetString();
                        datasets.Add(dataset);
                    }
                }
            }
        }
        catch
        {
            // Parse error
        }
        return datasets;
    }

    private string Cell(object? value) => UntrustedText.Cell(value, _options.MaxCellLength);

    // Structured data carries the same sanitized text as the text rendering; null stays null.
    private string? Clean(string? value) => value is null ? null : Cell(value);

    // A sanitized copy, so structured rows are capped and defanged like the text. The executor's result is left alone.
    private QueryResult SanitizeResult(QueryResult result, string formattedText)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);

        // Names that become equal after truncation are numbered, so that no column is lost.
        string Name(string original)
        {
            if (!names.TryGetValue(original, out var name))
            {
                var cell = Cell(original);
                name = cell;
                for (var suffix = 2; !used.Add(name); suffix++)
                {
                    name = $"{cell} ({suffix})";
                }

                names[original] = name;
            }

            return name;
        }

        return new QueryResult
        {
            Columns = result.Columns.Select(Name).ToList(),
            Rows = result.Rows
                .Select(row => row.ToDictionary(pair => Name(pair.Key), pair => pair.Value is string s ? Cell(s) : pair.Value))
                .ToList(),
            FormattedText = formattedText,
            Truncated = result.Truncated,
            RowLimit = result.RowLimit,
            Warnings = [.. result.Warnings]
        };
    }

    private WorkspaceInfo SanitizeWorkspace(WorkspaceInfo workspace) => new()
    {
        Id = Clean(workspace.Id),
        Name = Clean(workspace.Name),
        Description = Clean(workspace.Description),
        Type = Clean(workspace.Type),
        CapacityId = Clean(workspace.CapacityId)
    };

    private SemanticModelMetadata SanitizeMetadata(SemanticModelMetadata metadata) => new()
    {
        Id = Clean(metadata.Id),
        Name = Clean(metadata.Name),
        DisplayName = Clean(metadata.DisplayName),
        Source = Cell(metadata.Source),
        Warnings = metadata.Warnings.Select(warning => Cell(warning)).ToList(),
        Tables = metadata.Tables.Select(table => new TableMetadata
        {
            Name = Clean(table.Name),
            DisplayName = Clean(table.DisplayName),
            Description = Clean(table.Description),
            IsHidden = table.IsHidden,
            Columns = table.Columns.Select(column => new ColumnMetadata
            {
                Name = Clean(column.Name),
                DisplayName = Clean(column.DisplayName),
                DataType = Clean(column.DataType),
                Description = Clean(column.Description),
                IsHidden = column.IsHidden
            }).ToList()
        }).ToList(),
        Measures = metadata.Measures.Select(measure => new MeasureMetadata
        {
            Name = Clean(measure.Name),
            TableName = Clean(measure.TableName),
            Description = Clean(measure.Description),
            DataType = Clean(measure.DataType),
            FormatString = Clean(measure.FormatString),
            DisplayFolder = Clean(measure.DisplayFolder),
            Expression = Clean(measure.Expression)
        }).ToList(),
        Relationships = metadata.Relationships.Select(relationship => new RelationshipMetadata
        {
            FromTable = Clean(relationship.FromTable),
            FromColumn = Clean(relationship.FromColumn),
            ToTable = Clean(relationship.ToTable),
            ToColumn = Clean(relationship.ToColumn),
            IsActive = relationship.IsActive,
            CrossFilteringBehavior = Clean(relationship.CrossFilteringBehavior),
            Cardinality = Clean(relationship.Cardinality)
        }).ToList()
    };

    private string FormatWorkspaces(List<WorkspaceInfo> workspaces)
    {
        if (workspaces.Count == 0)
            return "No workspaces found";

        return UntrustedText.Delimit(workspaces.Select(w =>
        {
            var description = string.IsNullOrWhiteSpace(w.Description) ? "" : $" - {Cell(w.Description)}";
            return $"• {Cell(w.Name)} (ID: {Cell(w.Id)}, Type: {Cell(w.Type ?? "n/a")}, Capacity: {Cell(w.CapacityId ?? "n/a")}){description}";
        }));
    }

    private string FormatMetadata(SemanticModelMetadata metadata)
    {
        static string Hidden(bool hidden) => hidden ? " [hidden]" : "";
        string Note(string? text) => text is null ? "" : $" - {Cell(text)}";

        var lines = new List<string>();
        foreach (var table in metadata.Tables)
        {
            lines.Add($"Table: {Cell(table.DisplayName ?? table.Name)}{Hidden(table.IsHidden)}{Note(table.Description)}");
            foreach (var col in table.Columns)
            {
                lines.Add($"  - {Cell(col.DisplayName ?? col.Name)} ({Cell(col.DataType)}){Hidden(col.IsHidden)}{Note(col.Description)}");
            }
        }

        if (metadata.Measures.Count > 0)
        {
            lines.Add("Measures:");
            foreach (var measure in metadata.Measures)
            {
                lines.Add($"  - {Cell(measure.TableName)}.{Cell(measure.Name)} ({Cell(measure.DataType)}){Note(measure.Description)}");
                if (measure.FormatString is not null)
                    lines.Add($"    Format: {Cell(measure.FormatString)}");
                if (measure.DisplayFolder is not null)
                    lines.Add($"    Folder: {Cell(measure.DisplayFolder)}");
                if (measure.Expression is not null)
                    lines.Add($"    Expression: {Cell(measure.Expression)}");
            }
        }

        if (metadata.Relationships.Count > 0)
        {
            lines.Add("Relationships:");
            lines.AddRange(metadata.Relationships.Select(r =>
                $"  - {Cell(r.FromTable)}.{Cell(r.FromColumn)} -> {Cell(r.ToTable)}.{Cell(r.ToColumn)} (cardinality: {Cell(r.Cardinality ?? "n/a")}, cross filter: {Cell(r.CrossFilteringBehavior ?? "n/a")}, {(r.IsActive ? "active" : "inactive")})"));
        }

        lines.AddRange(metadata.Warnings.Select(warning => $"Warning: {Cell(warning)}"));

        return UntrustedText.Delimit(lines);
    }

    private string FormatDatasets(List<DatasetInfo> datasets)
    {
        if (datasets.Count == 0)
            return "No datasets found";

        return UntrustedText.Delimit(datasets.Select(ds => $"• {Cell(ds.Name)} (ID: {Cell(ds.Id)})"));
    }

    private DatasetInfo ParseDatasetDetails(string json)
    {
        var dataset = new DatasetInfo();
        try
        {
            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                var root = doc.RootElement;

                if (root.TryGetProperty("id", out var id))
                    dataset.Id = id.GetString();
                if (root.TryGetProperty("name", out var name))
                    dataset.Name = name.GetString();
                if (root.TryGetProperty("webUrl", out var webUrl))
                    dataset.WebUrl = webUrl.GetString();
                if (root.TryGetProperty("addRowsAPIEnabled", out var addRowsAPIEnabled))
                    dataset.AddRowsAPIEnabled = addRowsAPIEnabled.GetBoolean();
                if (root.TryGetProperty("configuredBy", out var configuredBy))
                    dataset.ConfiguredBy = configuredBy.GetString();
                if (root.TryGetProperty("isRefreshable", out var isRefreshable))
                    dataset.IsRefreshable = isRefreshable.GetBoolean();
                if (root.TryGetProperty("isEffectiveIdentityRequired", out var isEffectiveIdentityRequired))
                    dataset.IsEffectiveIdentityRequired = isEffectiveIdentityRequired.GetBoolean();
                if (root.TryGetProperty("isEffectiveIdentityRolesRequired", out var isEffectiveIdentityRolesRequired))
                    dataset.IsEffectiveIdentityRolesRequired = isEffectiveIdentityRolesRequired.GetBoolean();
                if (root.TryGetProperty("isOnPremGatewayRequired", out var isOnPremGatewayRequired))
                    dataset.IsOnPremGatewayRequired = isOnPremGatewayRequired.GetBoolean();
                if (root.TryGetProperty("targetStorageMode", out var targetStorageMode))
                    dataset.TargetStorageMode = targetStorageMode.GetString();
                if (root.TryGetProperty("createdDate", out var createdDate))
                    dataset.CreatedDate = createdDate.GetDateTime();
                if (root.TryGetProperty("createReportEmbedURL", out var createReportEmbedURL))
                    dataset.CreateReportEmbedURL = createReportEmbedURL.GetString();
                if (root.TryGetProperty("qnaEmbedURL", out var qnaEmbedURL))
                    dataset.QnaEmbedURL = qnaEmbedURL.GetString();

                if (root.TryGetProperty("queryScaleOutSettings", out var qsoSettings) && qsoSettings.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    dataset.QueryScaleOutSettings = new QueryScaleOutSettings();
                    if (qsoSettings.TryGetProperty("autoSyncReadOnlyReplicas", out var autoSync))
                        dataset.QueryScaleOutSettings.AutoSyncReadOnlyReplicas = autoSync.GetBoolean();
                    if (qsoSettings.TryGetProperty("maxReadOnlyReplicas", out var maxReplicas))
                        dataset.QueryScaleOutSettings.MaxReadOnlyReplicas = maxReplicas.GetInt32();
                }
            }
        }
        catch
        {
            // Parse error
        }
        return dataset;
    }

    private string FormatDatasetDetails(DatasetInfo dataset)
    {
        var lines = new List<string>
        {
            $"Dataset: {Cell(dataset.Name)}",
            $"ID: {Cell(dataset.Id)}",
            $"Web URL: {Cell(dataset.WebUrl)}"
        };

        if (dataset.ConfiguredBy != null)
            lines.Add($"Configured By: {Cell(dataset.ConfiguredBy)}");
        if (dataset.CreatedDate.HasValue)
            lines.Add($"Created Date: {dataset.CreatedDate.Value:yyyy-MM-dd HH:mm:ss}");
        if (dataset.TargetStorageMode != null)
            lines.Add($"Storage Mode: {Cell(dataset.TargetStorageMode)}");
        if (dataset.IsRefreshable.HasValue)
            lines.Add($"Is Refreshable: {dataset.IsRefreshable.Value}");
        if (dataset.AddRowsAPIEnabled.HasValue)
            lines.Add($"Push API Enabled: {dataset.AddRowsAPIEnabled.Value}");
        if (dataset.IsEffectiveIdentityRequired.HasValue)
            lines.Add($"Effective Identity Required: {dataset.IsEffectiveIdentityRequired.Value}");
        if (dataset.IsEffectiveIdentityRolesRequired.HasValue)
            lines.Add($"Effective Identity Roles Required: {dataset.IsEffectiveIdentityRolesRequired.Value}");
        if (dataset.IsOnPremGatewayRequired.HasValue)
            lines.Add($"On-Prem Gateway Required: {dataset.IsOnPremGatewayRequired.Value}");

        if (dataset.QueryScaleOutSettings != null)
        {
            lines.Add($"Query Scale-Out Settings:");
            lines.Add($"  Auto Sync Read-Only Replicas: {dataset.QueryScaleOutSettings.AutoSyncReadOnlyReplicas}");
            lines.Add($"  Max Read-Only Replicas: {dataset.QueryScaleOutSettings.MaxReadOnlyReplicas}");
        }

        return UntrustedText.Delimit(lines);
    }

    private List<DataSourceInfo> ParseDatasources(string json)
    {
        var datasources = new List<DataSourceInfo>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Array)
            {
                foreach (var dsItem in value.EnumerateArray())
                {
                    var datasource = new DataSourceInfo();
                    if (dsItem.TryGetProperty("datasourceType", out var type))
                        datasource.DatasourceType = type.GetString();
                    if (dsItem.TryGetProperty("datasourceId", out var dsId))
                        datasource.DatasourceId = dsId.GetString();
                    if (dsItem.TryGetProperty("gatewayId", out var gatewayId))
                        datasource.GatewayId = gatewayId.GetString();
                    if (dsItem.TryGetProperty("connectionString", out var connectionString))
                        datasource.ConnectionString = connectionString.GetString();
                    if (dsItem.TryGetProperty("name", out var name))
                        datasource.Name = name.GetString();

                    if (dsItem.TryGetProperty("connectionDetails", out var details) && details.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var property in details.EnumerateObject())
                        {
                            datasource.ConnectionDetails[property.Name] = property.Value.ValueKind switch
                            {
                                JsonValueKind.String => property.Value.GetString(),
                                JsonValueKind.Number => property.Value.ToString(),
                                JsonValueKind.True => "true",
                                JsonValueKind.False => "false",
                                _ => property.Value.GetRawText()
                            };
                        }
                    }

                    datasources.Add(datasource);
                }
            }
        }
        catch
        {
            // Parse error
        }

        return datasources;
    }

    private List<DatasetParameter> ParseDatasetParameters(string json)
    {
        var parameters = new List<DatasetParameter>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Array)
            {
                foreach (var parameterItem in value.EnumerateArray())
                {
                    var parameter = new DatasetParameter();
                    if (parameterItem.TryGetProperty("name", out var name))
                        parameter.Name = name.GetString();
                    if (parameterItem.TryGetProperty("type", out var type))
                        parameter.Type = type.GetString();
                    if (parameterItem.TryGetProperty("isRequired", out var isRequired))
                        parameter.IsRequired = isRequired.GetBoolean();
                    if (parameterItem.TryGetProperty("currentValue", out var currentValue))
                        parameter.CurrentValue = currentValue.GetString();
                    if (parameterItem.TryGetProperty("suggestedValues", out var suggestedValues) && suggestedValues.ValueKind == JsonValueKind.Array)
                    {
                        parameter.SuggestedValues.AddRange(suggestedValues.EnumerateArray().Select(v => v.GetString() ?? string.Empty));
                    }

                    parameters.Add(parameter);
                }
            }
        }
        catch
        {
            // Parse error
        }

        return parameters;
    }

    private List<DatasetRefresh> ParseRefreshHistory(string json)
    {
        var refreshes = new List<DatasetRefresh>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Array)
            {
                foreach (var refreshItem in value.EnumerateArray())
                {
                    var refresh = new DatasetRefresh();
                    if (refreshItem.TryGetProperty("refreshType", out var refreshType))
                        refresh.RefreshType = refreshType.GetString();
                    if (refreshItem.TryGetProperty("startTime", out var startTime) && startTime.ValueKind == JsonValueKind.String && DateTime.TryParse(startTime.GetString(), out var start))
                        refresh.StartTime = start;
                    if (refreshItem.TryGetProperty("endTime", out var endTime) && endTime.ValueKind == JsonValueKind.String && DateTime.TryParse(endTime.GetString(), out var end))
                        refresh.EndTime = end;
                    if (refreshItem.TryGetProperty("status", out var status))
                        refresh.Status = status.GetString();
                    if (refreshItem.TryGetProperty("requestId", out var requestId))
                        refresh.RequestId = requestId.GetString();
                    if (refreshItem.TryGetProperty("serviceExceptionJson", out var serviceExceptionJson))
                        refresh.ServiceExceptionJson = serviceExceptionJson.GetString();

                    if (refreshItem.TryGetProperty("refreshAttempts", out var attempts) && attempts.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var attemptItem in attempts.EnumerateArray())
                        {
                            var attempt = new RefreshAttempt();
                            if (attemptItem.TryGetProperty("attemptId", out var attemptId) && attemptId.ValueKind == JsonValueKind.Number)
                                attempt.AttemptId = attemptId.GetInt32();
                            if (attemptItem.TryGetProperty("startTime", out var attemptStart) && attemptStart.ValueKind == JsonValueKind.String && DateTime.TryParse(attemptStart.GetString(), out var attemptStartTime))
                                attempt.StartTime = attemptStartTime;
                            if (attemptItem.TryGetProperty("endTime", out var attemptEnd) && attemptEnd.ValueKind == JsonValueKind.String && DateTime.TryParse(attemptEnd.GetString(), out var attemptEndTime))
                                attempt.EndTime = attemptEndTime;
                            if (attemptItem.TryGetProperty("type", out var attemptType))
                                attempt.Type = attemptType.GetString();
                            if (attemptItem.TryGetProperty("serviceExceptionJson", out var attemptException))
                                attempt.ServiceExceptionJson = attemptException.GetString();

                            refresh.Attempts.Add(attempt);
                        }
                    }

                    refreshes.Add(refresh);
                }
            }
        }
        catch
        {
            // Parse error
        }

        return refreshes;
    }

    private List<DatasetUserAccess> ParseDatasetUsers(string json)
    {
        var users = new List<DatasetUserAccess>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Array)
            {
                foreach (var userItem in value.EnumerateArray())
                {
                    var user = new DatasetUserAccess();
                    if (userItem.TryGetProperty("identifier", out var identifier))
                        user.Identifier = identifier.GetString();
                    if (userItem.TryGetProperty("principalType", out var principalType))
                        user.PrincipalType = principalType.GetString();
                    if (userItem.TryGetProperty("datasetUserAccessRight", out var accessRight))
                        user.AccessRight = accessRight.GetString();

                    users.Add(user);
                }
            }
        }
        catch
        {
            // Parse error
        }

        return users;
    }

    private string FormatDatasources(List<DataSourceInfo> datasources)
    {
        if (datasources.Count == 0)
            return "No datasources found";

        return UntrustedText.Delimit(
            datasources.Select(ds =>
            {
                var details = ds.ConnectionDetails.Count > 0
                    ? string.Join(", ", ds.ConnectionDetails.Select(kv => $"{Cell(kv.Key)}:{Cell(kv.Value)}"))
                    : "no connection details";
                return $"{Cell(ds.DatasourceType ?? "Unknown")} (ID: {Cell(ds.DatasourceId ?? "n/a")}, Gateway: {Cell(ds.GatewayId ?? "n/a")}) | {details}";
            }));
    }

    private string FormatDatasetParameters(List<DatasetParameter> parameters)
    {
        if (parameters.Count == 0)
            return "No parameters found";

        return UntrustedText.Delimit(
            parameters.Select(p =>
            {
                var suggestions = p.SuggestedValues.Count > 0
                    ? string.Join(",", p.SuggestedValues.Select(value => Cell(value)))
                    : "none";
                return $"{Cell(p.Name)} ({Cell(p.Type)}) Required: {p.IsRequired} Current: {Cell(p.CurrentValue ?? "n/a")} Suggested: {suggestions}";
            }));
    }

    private string FormatRefreshHistory(List<DatasetRefresh> refreshes)
    {
        if (refreshes.Count == 0)
            return "No refresh history found";

        return UntrustedText.Delimit(
            refreshes.Select(r =>
            {
                var attempts = r.Attempts.Count > 0
                    ? string.Join("; ", r.Attempts.Select(a => $"Attempt {a.AttemptId}: {Cell(a.Type)} {a.StartTime:u}->{a.EndTime:u}"))
                    : "No attempts";
                return $"{Cell(r.Status ?? "Unknown")} | Type: {Cell(r.RefreshType ?? "n/a")} | Start: {r.StartTime:u} | End: {r.EndTime:u} | RequestId: {Cell(r.RequestId ?? "n/a")} | Attempts: {attempts}";
            }));
    }

    private string FormatDatasetUsers(List<DatasetUserAccess> users)
    {
        if (users.Count == 0)
            return "No users found";

        return UntrustedText.Delimit(
            users.Select(u => $"{Cell(u.Identifier)} | {Cell(u.PrincipalType)} | {Cell(u.AccessRight)}"));
    }
}
