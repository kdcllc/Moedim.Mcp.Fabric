using System.Buffers.Binary;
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
    private const long MaxBytesPerCell = 64 * 1024;
    private const long MaxBodyBytes = 256 * 1024 * 1024;
    private const byte SchemaHeader = 1;
    private const byte DictionaryBatchHeader = 2;
    private const byte RecordBatchHeader = 3;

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
        if (ResourceIds.Error(request.WorkspaceId, request.DatasetId) is { } invalid)
        {
            return Failure(invalid, null);
        }

        int? statusCode = null;
        try
        {
            var url = $"{_apiBaseUrl}/groups/{Uri.EscapeDataString(request.WorkspaceId)}/datasets/{Uri.EscapeDataString(request.DatasetId)}/executeDaxQueries";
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
            var start = stream.Position;
            var rest = bytes.AsSpan((int)start);

            // A stream holding only the end-of-stream marker has no schema; step over it without a reader.
            var marker = EndOfStreamMarkerLength(rest);
            if (marker > 0)
            {
                stream.Position += marker;
                continue;
            }

            using var reader = new ArrowStreamReader(stream, new CompressionCodecFactory(), leaveOpen: true);
            Schema? schema = null;
            try
            {
                // Checked first because the reader allocates whatever length the stream claims.
                var schemaLength = CheckSchemaMessage(rest);

                // Read before the first batch, so a damaged error rowset is still recognised.
                schema = reader.Schema ?? throw new InvalidDataException();
                var cap = Math.Min(MaxBodyBytes, Math.Max(rowLimit, 1L) * Math.Max(schema.FieldsList.Count, 1) * MaxBytesPerCell);
                CheckBatchMessages(rest[schemaLength..], cap);
                var batch = await reader.ReadNextRecordBatchAsync(cancellationToken);

                if (IsErrorRowset(schema))
                {
                    using (batch)
                    {
                        return Failure(ErrorMessage(schema.Metadata, batch), statusCode);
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

                result ??= current;
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentOutOfRangeException or IOException or InvalidOperationException)
            {
                // An error rowset whose body is damaged is still an error.
                if (schema is not null && IsErrorRowset(schema))
                {
                    return Failure(ErrorMessage(schema.Metadata, null), statusCode);
                }

                if (result is null)
                {
                    return Failure("The query response could not be decoded", statusCode);
                }

                result.Warnings.Add("part of the response after the first result could not be decoded and was ignored");
                break;
            }

            if (stream.Position <= start)
            {
                break;
            }
        }

        return new DaxExecutionResult { Success = true, Result = result ?? new QueryResult { RowLimit = rowLimit }, StatusCode = statusCode };
    }

    // The continuation marker followed by a zero length, or the older form holding only the zero length.
    private static int EndOfStreamMarkerLength(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 4 && BinaryPrimitives.ReadInt32LittleEndian(bytes) == 0)
        {
            return 4;
        }

        return bytes.Length >= 8
            && BinaryPrimitives.ReadInt32LittleEndian(bytes) == -1
            && BinaryPrimitives.ReadInt32LittleEndian(bytes[4..]) == 0
                ? 8
                : 0;
    }

    // The length of the leading schema message, which carries no body.
    private static int CheckSchemaMessage(ReadOnlySpan<byte> bytes)
    {
        if (!TryReadMessage(bytes, out var metadata, out var bodyStart, out var bodyLength)
            || HeaderType(metadata) != SchemaHeader
            || bodyLength != 0)
        {
            throw new InvalidDataException();
        }

        return bodyStart;
    }

    // Walks the rest of one IPC stream and rejects any allocation beyond the cap before the reader makes it.
    private static void CheckBatchMessages(ReadOnlySpan<byte> bytes, long cap)
    {
        while (TryReadMessage(bytes, out var metadata, out var bodyStart, out var bodyLength))
        {
            if (bodyLength > cap)
            {
                throw new InvalidDataException();
            }

            CheckUncompressedSize(metadata, bytes.Slice(bodyStart, (int)bodyLength), cap);
            bytes = bytes[(bodyStart + (int)bodyLength)..];
        }
    }

    // False at the end of the stream; throws when a claimed length does not fit in the remaining bytes.
    private static bool TryReadMessage(
        ReadOnlySpan<byte> bytes, out ReadOnlySpan<byte> metadata, out int bodyStart, out long bodyLength)
    {
        metadata = default;
        bodyStart = 0;
        bodyLength = 0;
        var prefix = bytes.Length >= 4 && BinaryPrimitives.ReadInt32LittleEndian(bytes) == -1 ? 8 : 4;
        if (bytes.Length < prefix)
        {
            return false;
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(bytes[(prefix - 4)..]);
        if (length == 0)
        {
            return false;
        }

        if (length < 0 || length > bytes.Length - prefix)
        {
            throw new InvalidDataException();
        }

        metadata = bytes.Slice(prefix, length);
        bodyStart = prefix + length;

        // Message.bodyLength is the fourth field of the flatbuffer table.
        var position = Field(metadata, Table(metadata, 0), 3, sizeof(long));
        bodyLength = position == 0 ? 0 : BinaryPrimitives.ReadInt64LittleEndian(metadata[position..]);
        if (bodyLength < 0 || bodyLength > bytes.Length - bodyStart)
        {
            throw new InvalidDataException();
        }

        return true;
    }

    private static byte HeaderType(ReadOnlySpan<byte> metadata)
    {
        var position = Field(metadata, Table(metadata, 0), 1, sizeof(byte));
        return position == 0 ? (byte)0 : metadata[position];
    }

    // A compressed buffer starts with its uncompressed size, which the reader allocates.
    private static void CheckUncompressedSize(ReadOnlySpan<byte> metadata, ReadOnlySpan<byte> body, long cap)
    {
        var type = HeaderType(metadata);
        if (type is not (RecordBatchHeader or DictionaryBatchHeader))
        {
            return;
        }

        var header = Field(metadata, Table(metadata, 0), 2, sizeof(int));
        if (header == 0)
        {
            throw new InvalidDataException();
        }

        var batch = Table(metadata, header);
        if (type == DictionaryBatchHeader)
        {
            var data = Field(metadata, batch, 1, sizeof(int));
            batch = data == 0 ? throw new InvalidDataException() : Table(metadata, data);
        }

        // RecordBatch.compression is the fourth field and RecordBatch.buffers the third.
        var buffers = Field(metadata, batch, 2, sizeof(int));
        if (Field(metadata, batch, 3, sizeof(int)) == 0 || buffers == 0)
        {
            return;
        }

        var vector = Table(metadata, buffers);
        var count = BinaryPrimitives.ReadInt32LittleEndian(metadata[vector..]);
        long total = 0;
        for (var i = 0; i < count; i++)
        {
            // Each buffer is a pair of 64-bit values: offset and length within the body.
            var entry = metadata[(vector + 4 + (i * 16))..];
            var offset = BinaryPrimitives.ReadInt64LittleEndian(entry);
            var length = BinaryPrimitives.ReadInt64LittleEndian(entry[8..]);
            if (length == 0)
            {
                continue;
            }

            if (offset < 0 || length < 8 || offset > body.Length - length)
            {
                throw new InvalidDataException();
            }

            // -1 marks a buffer stored uncompressed.
            var size = BinaryPrimitives.ReadInt64LittleEndian(body[(int)offset..]);
            if (size == -1)
            {
                size = length - 8;
            }

            if (size < 0 || size > cap - total)
            {
                throw new InvalidDataException();
            }

            total += size;
        }
    }

    // Follows the flatbuffer offset stored at the position.
    private static int Table(ReadOnlySpan<byte> buffer, int position)
        => position + BinaryPrimitives.ReadInt32LittleEndian(buffer[position..]);

    // The position of a table field, or 0 when the field is absent. The whole field must lie inside the buffer.
    private static int Field(ReadOnlySpan<byte> buffer, int table, int index, int width)
    {
        var vtable = table - BinaryPrimitives.ReadInt32LittleEndian(buffer[table..]);
        var entry = 4 + (index * 2);
        if (entry + 2 > BinaryPrimitives.ReadUInt16LittleEndian(buffer[vtable..]))
        {
            return 0;
        }

        var offset = BinaryPrimitives.ReadUInt16LittleEndian(buffer[(vtable + entry)..]);
        if (offset == 0)
        {
            return 0;
        }

        var position = (long)table + offset;
        return position >= 0 && position <= buffer.Length - width ? (int)position : throw new InvalidDataException();
    }

    private static bool IsErrorRowset(Schema schema)
        => schema.Metadata is { } metadata
            && metadata.TryGetValue("IsError", out var isError)
            && string.Equals(isError, "true", StringComparison.OrdinalIgnoreCase);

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
