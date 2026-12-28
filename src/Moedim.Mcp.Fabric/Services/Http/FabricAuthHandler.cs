using System.Net.Http.Headers;
using Azure.Core;

namespace Moedim.Mcp.Fabric.Services.Http;

/// <summary>
/// HTTP handler that adds a bearer token to each outgoing Fabric request.
/// </summary>
public sealed class FabricAuthHandler : DelegatingHandler
{
    private readonly TokenCredential _credential;
    private readonly string _scope;

    /// <summary>
    /// Initializes a new instance of the <see cref="FabricAuthHandler"/> class.
    /// </summary>
    /// <param name="credential">The token credential</param>
    /// <param name="scope">The token scope</param>
    public FabricAuthHandler(TokenCredential credential, string scope)
    {
        ArgumentNullException.ThrowIfNull(credential);
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);

        _credential = credential;
        _scope = scope;
    }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // The registered pipeline passes a CachingTokenCredential, so asking on every attempt is cheap.
        var token = await _credential
            .GetTokenAsync(new TokenRequestContext([_scope]), cancellationToken)
            .ConfigureAwait(false);

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);

        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }
}
