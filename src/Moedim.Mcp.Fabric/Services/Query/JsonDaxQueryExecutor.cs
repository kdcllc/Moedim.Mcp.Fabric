using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Moedim.Mcp.Fabric.Configuration;
using Moedim.Mcp.Fabric.Models;
using Moedim.Mcp.Fabric.Services.Http;

namespace Moedim.Mcp.Fabric.Services.Query;

/// <summary>
/// Executes DAX queries through the Power BI executeQueries endpoint, which returns JSON results.
/// </summary>
public sealed class JsonDaxQueryExecutor : IDaxQueryExecutor
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly string _apiBaseUrl;

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonDaxQueryExecutor"/> class.
    /// </summary>
    /// <param name="httpClientFactory">Factory for creating HTTP clients</param>
    /// <param name="options">Fabric configuration options</param>
    public JsonDaxQueryExecutor(IHttpClientFactory httpClientFactory, IOptions<FabricOptions> options)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
        _httpClientFactory = httpClientFactory;
        _apiBaseUrl = options.Value.ApiBaseUrl.TrimEnd('/');
    }

    /// <inheritdoc />
    public async Task<DaxExecutionResult> ExecuteAsync(DaxExecutionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (ResourceIds.Error(request.WorkspaceId, request.DatasetId) is { } invalid)
        {
            return Failure(invalid, null);
        }

        int? statusCode = null;
        try
        {
            var url = $"{_apiBaseUrl}/groups/{Uri.EscapeDataString(request.WorkspaceId)}/datasets/{Uri.EscapeDataString(request.DatasetId)}/executeQueries";
            var body = new
            {
                queries = new[] { new { query = request.Query } },
                serializerSettings = new { includeNulls = true }
            };

            var client = _httpClientFactory.CreateClient(FabricHttpClientNames.PowerBi);
            using var content = JsonContent.Create(body);
            using var response = await client.PostAsync(url, content, cancellationToken);
            statusCode = (int)response.StatusCode;
            var json = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return Failure(string.IsNullOrWhiteSpace(json) ? $"Request failed with status {statusCode}" : json, statusCode);
            }

            return Parse(json, request.RowLimit, statusCode.Value);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failure(ex.Message, statusCode);
        }
    }

    private static DaxExecutionResult Failure(string raw, int? statusCode)
        => new() { Success = false, Error = DaxErrorSanitizer.Sanitize(raw), StatusCode = statusCode };

    private static DaxExecutionResult Parse(string json, int rowLimit, int statusCode)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (HasError(root))
        {
            return Failure(root.GetRawText(), statusCode);
        }

        var results = root.GetProperty("results");
        if (results.GetArrayLength() == 0)
        {
            return Empty(rowLimit, statusCode);
        }

        var first = results[0];
        if (HasError(first))
        {
            return Failure(first.GetRawText(), statusCode);
        }

        var tables = first.GetProperty("tables");
        if (tables.GetArrayLength() == 0)
        {
            return Empty(rowLimit, statusCode);
        }

        var table = tables[0];
        var columnNames = new List<string>();
        if (table.TryGetProperty("columns", out var columns))
        {
            foreach (var column in columns.EnumerateArray())
            {
                if (column.TryGetProperty("name", out var name))
                {
                    columnNames.Add(name.GetString() ?? string.Empty);
                }
            }
        }

        var keptRows = new List<Dictionary<string, object?>>();
        var rowsAvailable = 0;
        if (table.TryGetProperty("rows", out var rows) && rows.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in rows.EnumerateArray())
            {
                var values = new Dictionary<string, object?>();
                if (row.ValueKind == JsonValueKind.Object)
                {
                    foreach (var property in row.EnumerateObject())
                    {
                        if (!columnNames.Contains(property.Name))
                        {
                            columnNames.Add(property.Name);
                        }

                        values[property.Name] = ConvertElement(property.Value);
                    }
                }
                else if (row.ValueKind == JsonValueKind.Array)
                {
                    var index = 0;
                    foreach (var element in row.EnumerateArray())
                    {
                        if (index == columnNames.Count)
                        {
                            columnNames.Add($"Column{index + 1}");
                        }

                        values[columnNames[index++]] = ConvertElement(element);
                    }
                }

                if (values.Count > 0 && ++rowsAvailable <= rowLimit)
                {
                    keptRows.Add(values);
                }
            }
        }

        var result = new QueryResult
        {
            Columns = columnNames,
            Rows = keptRows,
            RowLimit = rowLimit,
            Truncated = rowsAvailable > rowLimit
        };

        return new DaxExecutionResult { Success = true, Result = result, StatusCode = statusCode };
    }

    // Without a table there is no column metadata, so no column names are reported.
    private static DaxExecutionResult Empty(int rowLimit, int statusCode)
        => new() { Success = true, Result = new QueryResult { RowLimit = rowLimit }, StatusCode = statusCode };

    private static bool HasError(JsonElement element)
        => element.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null;

    private static object? ConvertElement(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.Number => element.TryGetInt64(out var longVal) ? longVal : element.GetDecimal(),
            JsonValueKind.String => element.GetString(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            _ => element.GetRawText()
        };
    }
}

/// <summary>
/// Validates the ids that become URL path segments.
/// </summary>
internal static class ResourceIds
{
    public static string? Error(string workspaceId, string datasetId)
        => WorkspaceError(workspaceId) ?? (IsValid(datasetId) ? null : "Invalid dataset id");

    public static string? WorkspaceError(string workspaceId)
        => IsValid(workspaceId) ? null : "Invalid workspace id";

    // Dot segments are collapsed by URI normalisation even when escaped, so they would change the path.
    private static bool IsValid(string? id)
        => id is not (null or "" or "." or "..") && id.AsSpan().IndexOfAny("/\\?#") < 0;
}
