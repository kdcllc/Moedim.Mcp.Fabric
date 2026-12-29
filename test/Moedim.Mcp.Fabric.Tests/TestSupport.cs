using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Apache.Arrow;
using Apache.Arrow.Compression;
using Apache.Arrow.Ipc;
using Azure.Core;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Moedim.Mcp.Fabric.Configuration;
using Moedim.Mcp.Fabric.Services.Http;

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

/// <summary>A single-tenant test issuer: signs user tokens and supplies the matching validation metadata.</summary>
internal sealed class TestJwtIssuer : IDisposable
{
    public const string TenantId = "11111111-1111-1111-1111-111111111111";
    public const string ClientId = "22222222-2222-2222-2222-222222222222";
    public const string Audience = $"api://{ClientId}";
    public const string Authority = $"https://login.microsoftonline.com/{TenantId}/v2.0";

    private readonly RSA _rsa = RSA.Create(2048);

    public void Dispose() => _rsa.Dispose();

    public OpenIdConnectConfiguration CreateConfiguration(string metadataIssuer = Authority)
    {
        var configuration = new OpenIdConnectConfiguration { Issuer = metadataIssuer };
        configuration.SigningKeys.Add(new RsaSecurityKey(_rsa));
        return configuration;
    }

    /// <summary>A token signed by this issuer's key; valid unless an argument says otherwise.</summary>
    /// <param name="subject">The sub claim.</param>
    /// <param name="issuer">The iss claim.</param>
    /// <param name="audience">The aud claim.</param>
    /// <param name="scope">The scp claim, or null to omit it.</param>
    /// <param name="expires">The expiry; the token starts an hour (and a minute) before it.</param>
    public string Token(
        string subject = "user",
        string issuer = Authority,
        string audience = Audience,
        string? scope = "access_as_user",
        DateTime? expires = null)
        => new JsonWebTokenHandler().CreateToken(Descriptor(
            subject,
            new SigningCredentials(new RsaSecurityKey(_rsa), SecurityAlgorithms.RsaSha256),
            issuer,
            audience,
            scope,
            expires));

    /// <summary>The same claims as <see cref="Token"/> with no signature (alg: none).</summary>
    public static string UnsignedToken(string subject = "user")
        => new JsonWebTokenHandler().CreateToken(Descriptor(subject, signingCredentials: null));

    private static SecurityTokenDescriptor Descriptor(
        string subject,
        SigningCredentials? signingCredentials,
        string issuer = Authority,
        string audience = Audience,
        string? scope = "access_as_user",
        DateTime? expires = null)
    {
        var expiry = expires ?? DateTime.UtcNow.AddHours(1);
        var claims = new Dictionary<string, object> { ["sub"] = subject };
        if (scope is not null)
        {
            claims["scp"] = scope;
        }

        return new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Claims = claims,
            IssuedAt = expiry.AddMinutes(-61),
            NotBefore = expiry.AddMinutes(-61),
            Expires = expiry,
            SigningCredentials = signingCredentials
        };
    }
}

internal sealed record OnBehalfOfCall(string Subject, string Scope, bool ForceRefresh);

/// <summary>
/// Fake On-Behalf-Of client whose tokens name the user (the assertion's sub claim) and the audience:
/// obo-{powerbi|fabric}-token-for-{sub}, with a -refreshed suffix when the cache was bypassed.
/// </summary>
internal sealed class PerUserOnBehalfOfClient : IOnBehalfOfClient
{
    public const string PowerBiScope = "https://analysis.windows.net/powerbi/api/.default";
    public const string FabricScope = "https://api.fabric.microsoft.com/.default";

    public List<OnBehalfOfCall> Calls { get; } = [];

    /// <summary>Returns the exception to fail a scope's exchange with, or null to issue a token.</summary>
    public Func<string, Exception?>? FailureForScope { get; set; }

    public Task<AccessToken> AcquireTokenOnBehalfOfAsync(
        string userAssertion,
        IReadOnlyList<string> scopes,
        bool forceRefresh,
        CancellationToken cancellationToken)
    {
        var subject = new JsonWebToken(userAssertion).Subject;
        var scope = string.Join(' ', scopes);
        Calls.Add(new OnBehalfOfCall(subject, scope, forceRefresh));

        if (FailureForScope?.Invoke(scope) is { } failure)
        {
            return Task.FromException<AccessToken>(failure);
        }

        var audience = scope == FabricScope ? "fabric" : "powerbi";
        var suffix = forceRefresh ? "-refreshed" : string.Empty;
        return Task.FromResult(new AccessToken($"obo-{audience}-token-for-{subject}{suffix}", DateTimeOffset.UtcNow.AddHours(1)));
    }
}
