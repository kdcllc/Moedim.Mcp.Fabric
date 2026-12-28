using System.Net;
using System.Text;
using System.Text.Json;
using Apache.Arrow;
using Apache.Arrow.Compression;
using Apache.Arrow.Ipc;
using Azure.Core;
using Microsoft.Extensions.Options;
using Moedim.Mcp.Fabric.Configuration;

namespace Moedim.Mcp.Fabric.Tests;

internal sealed record CapturedRequest(HttpMethod Method, Uri Uri, string Body, string? Authorization, string Accept);

internal sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly Queue<HttpResponseMessage> _responses = new();
    private readonly Func<CapturedRequest, HttpResponseMessage>? _responder;

    public StubHttpMessageHandler(params HttpResponseMessage[] responses)
    {
        foreach (var response in responses)
        {
            _responses.Enqueue(response);
        }
    }

    public StubHttpMessageHandler(Func<CapturedRequest, HttpResponseMessage> responder) => _responder = responder;

    public List<CapturedRequest> Requests { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var captured = new CapturedRequest(
            request.Method,
            request.RequestUri!,
            request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken),
            request.Headers.Authorization?.ToString(),
            request.Headers.Accept.ToString());
        Requests.Add(captured);

        if (_responder is not null)
        {
            return _responder(captured);
        }

        return _responses.Count > 0
            ? _responses.Dequeue()
            : throw new InvalidOperationException("No responses configured for handler.");
    }
}

internal sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
}

internal sealed class FakeTokenCredential(Func<DateTimeOffset>? expiresOn = null, DateTimeOffset? refreshOn = null, Task? gate = null)
    : TokenCredential
{
    private int _calls;

    public int Calls => _calls;

    public List<string> Scopes { get; } = new();

    public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
    {
        var call = Interlocked.Increment(ref _calls);
        Scopes.Add(string.Join(' ', requestContext.Scopes));
        var expires = expiresOn?.Invoke() ?? DateTimeOffset.UtcNow.AddHours(1);
        return refreshOn is { } refresh
            ? new AccessToken($"token-{call}", expires, refresh)
            : new AccessToken($"token-{call}", expires);
    }

    public override async ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken)
    {
        var token = GetToken(requestContext, cancellationToken);
        if (gate is not null)
        {
            await gate;
        }

        return token;
    }
}

internal static class TestData
{
    public static IOptions<FabricOptions> Options(
        FabricQueryEndpoint endpoint = FabricQueryEndpoint.Arrow,
        int maxRows = 500,
        string? datasetId = "dataset-123")
        => Microsoft.Extensions.Options.Options.Create(new FabricOptions
        {
            WorkspaceId = "workspace-abc",
            DefaultDatasetId = datasetId,
            QueryEndpoint = endpoint,
            MaxRows = maxRows
        });

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Arrow(params byte[][] streams)
        => new(HttpStatusCode.OK) { Content = new ByteArrayContent(streams.SelectMany(s => s).ToArray()) };

    /// <summary>The DAX text of a captured executor request body.</summary>
    public static string Query(string body)
    {
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        return root.TryGetProperty("queries", out var queries)
            ? queries[0].GetProperty("query").GetString()!
            : root.GetProperty("query").GetString()!;
    }

    public static byte[] StringStream(string[] columns, params string?[][] rows)
        => Stream(
            columns.Select(c => new Field(c, Apache.Arrow.Types.StringType.Default, true)),
            columns.Select((_, i) =>
            {
                var builder = new StringArray.Builder();
                foreach (var row in rows)
                {
                    if (row[i] is { } value)
                    {
                        builder.Append(value);
                    }
                    else
                    {
                        builder.AppendNull();
                    }
                }

                return (IArrowArray)builder.Build();
            }),
            rows.Length);

    public static byte[] Stream(
        IEnumerable<Field> fields,
        IEnumerable<IArrowArray> arrays,
        int length,
        IEnumerable<KeyValuePair<string, string>>? metadata = null)
    {
        var schema = new Schema(fields.ToList(), metadata);
        using var stream = new MemoryStream();
        using (var batch = new RecordBatch(schema, arrays.ToList(), length))
        using (var writer = new ArrowStreamWriter(stream, schema, leaveOpen: true, new IpcOptions
        {
            CompressionCodec = CompressionCodecType.Lz4Frame,
            CompressionCodecFactory = new CompressionCodecFactory()
        }))
        {
            writer.WriteRecordBatch(batch);
            writer.WriteEnd();
        }

        return stream.ToArray();
    }
}
