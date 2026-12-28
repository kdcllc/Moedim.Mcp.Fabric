using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Apache.Arrow;
using Apache.Arrow.Compression;
using Apache.Arrow.Ipc;
using Microsoft.Extensions.Options;
using Moedim.Mcp.Fabric.Configuration;
using Moedim.Mcp.Fabric.Models;
using Moedim.Mcp.Fabric.Services.Http;

namespace Moedim.Mcp.Fabric.Services.Query;

/// <summary>
/// Executes DAX queries through the Power BI executeDaxQueries endpoint, which returns Apache Arrow IPC streams.
/// </summary>
public sealed class ArrowDaxQueryExecutor : IDaxQueryExecutor
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly string _apiBaseUrl;
    private readonly int _queryTimeoutSeconds;

    /// <summary>
    /// Initializes a new instance of the <see cref="ArrowDaxQueryExecutor"/> class.
    /// </summary>
    /// <param name="httpClientFactory">Factory for creating HTTP clients</param>
    /// <param name="options">Fabric configuration options</param>
    public ArrowDaxQueryExecutor(IHttpClientFactory httpClientFactory, IOptions<FabricOptions> options)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
        _httpClientFactory = httpClientFactory;
        _apiBaseUrl = options.Value.ApiBaseUrl.TrimEnd('/');
        _queryTimeoutSeconds = options.Value.QueryTimeoutSeconds;
    }

    /// <inheritdoc />
    public async Task<DaxExecutionResult> ExecuteAsync(DaxExecutionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        int? statusCode = null;
        try
        {
            var url = $"{_apiBaseUrl}/groups/{request.WorkspaceId}/datasets/{request.DatasetId}/executeDaxQueries";
            var body = new
            {
                query = request.Query,
                // One extra row reveals whether the result was truncated.
                resultSetRowCountLimit = request.RowLimit + 1,
                queryTimeout = _queryTimeoutSeconds
            };

            var client = _httpClientFactory.CreateClient(FabricHttpClientNames.PowerBi);
            using var content = JsonContent.Create(body);
            using var message = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.apache.arrow.stream"));
            using var response = await client.SendAsync(message, cancellationToken);
            statusCode = (int)response.StatusCode;

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(cancellationToken);
                return Failure(string.IsNullOrWhiteSpace(error) ? $"Request failed with status {statusCode}" : error, statusCode);
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return await DecodeAsync(bytes, request.RowLimit, statusCode.Value, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failure(ex.Message, statusCode);
        }
    }

    private static DaxExecutionResult Failure(string raw, int? statusCode)
        => new() { Success = false, Error = DaxErrorSanitizer.Sanitize(raw), StatusCode = statusCode };

    private static async Task<DaxExecutionResult> DecodeAsync(byte[] bytes, int rowLimit, int statusCode, CancellationToken cancellationToken)
    {
        if (bytes.Length == 0)
        {
            return Failure("The query returned an empty response", statusCode);
        }

        using var stream = new MemoryStream(bytes, writable: false);
        QueryResult? result = null;

        // The body is one or more concatenated IPC streams: one per EVALUATE, possibly followed by an error rowset.
        while (stream.Position < stream.Length)
        {
            using var reader = new ArrowStreamReader(stream, new CompressionCodecFactory(), leaveOpen: true);
            var batch = await reader.ReadNextRecordBatchAsync(cancellationToken);
            var schema = reader.Schema;

            // A stream holding only the end-of-stream marker has no schema.
            if (schema is null)
            {
                continue;
            }

            if (schema.Metadata is { } metadata
                && metadata.TryGetValue("IsError", out var isError)
                && string.Equals(isError, "true", StringComparison.OrdinalIgnoreCase))
            {
                using (batch)
                {
                    return Failure(ErrorMessage(metadata, batch), statusCode);
                }
            }

            // Only the first data rowset is returned; later streams are still read to surface errors.
            var isFirst = result is null;
            var current = new QueryResult { Columns = schema.FieldsList.Select(field => field.Name).ToList(), RowLimit = rowLimit };

            while (batch is not null)
            {
                using (batch)
                {
                    if (isFirst)
                    {
                        AddRows(current, batch);
                    }
                }

                batch = await reader.ReadNextRecordBatchAsync(cancellationToken);
            }

            // Without rows the result carries no columns either.
            if (current.Rows.Count == 0)
            {
                current.Columns.Clear();
            }

            result ??= current;
        }

        return new DaxExecutionResult { Success = true, Result = result ?? new QueryResult { RowLimit = rowLimit }, StatusCode = statusCode };
    }

    private static void AddRows(QueryResult result, RecordBatch batch)
    {
        for (var i = 0; i < batch.Length; i++)
        {
            if (result.Rows.Count >= result.RowLimit)
            {
                result.Truncated = true;
                return;
            }

            var row = new Dictionary<string, object?>();
            for (var column = 0; column < result.Columns.Count; column++)
            {
                row[result.Columns[column]] = GetValue(batch.Column(column), i);
            }

            result.Rows.Add(row);
        }
    }

    private static string ErrorMessage(IReadOnlyDictionary<string, string> metadata, RecordBatch? batch)
    {
        if (metadata.TryGetValue("FaultString", out var fault) && !string.IsNullOrWhiteSpace(fault))
        {
            return fault;
        }

        if (batch is { Length: > 0 })
        {
            foreach (var name in new[] { "ErrorDescription", "ErrorMessage" })
            {
                var index = batch.Schema.GetFieldIndex(name);
                if (index >= 0 && GetValue(batch.Column(index), 0) is string message && !string.IsNullOrWhiteSpace(message))
                {
                    return message;
                }
            }
        }

        return "Query failed";
    }

    private static object? GetValue(IArrowArray array, int index)
    {
        if (array.IsNull(index))
        {
            return null;
        }

        return array switch
        {
            StringArray a => a.GetString(index),
            Int32Array a => a.GetValue(index),
            Int64Array a => a.GetValue(index),
            DoubleArray a => a.GetValue(index),
            // Values beyond the range of System.Decimal stay as text.
            Decimal128Array a => ToDecimal(a.GetString(index)),
            Decimal256Array a => ToDecimal(a.GetString(index)),
            BooleanArray a => a.GetValue(index),
            Date32Array a => a.GetDateTime(index),
            Date64Array a => a.GetDateTime(index),
            TimestampArray a => ToTimestamp(a, index),
            DictionaryArray a => GetDictionaryValue(a, index),
            Int8Array a => Text(a.GetValue(index)),
            Int16Array a => Text(a.GetValue(index)),
            UInt8Array a => Text(a.GetValue(index)),
            UInt16Array a => Text(a.GetValue(index)),
            UInt32Array a => Text(a.GetValue(index)),
            UInt64Array a => Text(a.GetValue(index)),
            FloatArray a => Text(a.GetValue(index)),
            BinaryArray a => Convert.ToBase64String(a.GetBytes(index)),
            _ => $"[unsupported {array.Data.DataType.Name}]"
        };
    }

    private static string? Text<T>(T? value)
        where T : struct, IFormattable
        => value?.ToString(null, CultureInfo.InvariantCulture);

    private static object? ToDecimal(string? value)
        => decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number) ? number : value;

    private static object? ToTimestamp(TimestampArray array, int index)
    {
        var value = array.GetTimestamp(index);
        var type = (Apache.Arrow.Types.TimestampType)array.Data.DataType;

        // A timestamp without a time zone is a wall clock value, not a point in time.
        return string.IsNullOrEmpty(type.Timezone) ? value?.DateTime : value;
    }

    private static object? GetDictionaryValue(DictionaryArray array, int index)
    {
        var key = array.Indices switch
        {
            Int8Array a => (int?)a.GetValue(index),
            Int16Array a => a.GetValue(index),
            Int32Array a => a.GetValue(index),
            Int64Array a => (int?)a.GetValue(index),
            UInt8Array a => a.GetValue(index),
            UInt16Array a => a.GetValue(index),
            UInt32Array a => (int?)a.GetValue(index),
            _ => null
        };

        return key is { } position ? GetValue(array.Dictionary, position) : null;
    }
}
