using System.Net;
using System.Net.Http.Headers;
using Azure.Core;

namespace Moedim.Mcp.Fabric.Services.Http;

/// <summary>
/// HTTP handler that adds a bearer token to each outgoing Fabric request. On a 401 response it evicts the
/// cached token, when the credential implements <see cref="ITokenCacheInvalidator"/>, and resends once.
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

        var context = new TokenRequestContext([_scope]);
        await AuthorizeAsync(request, context, cancellationToken).ConfigureAwait(false);

        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.Unauthorized || _credential is not ITokenCacheInvalidator invalidator)
        {
            return response;
        }

        response.Dispose();
        invalidator.Invalidate(context);
        await AuthorizeAsync(request, context, cancellationToken).ConfigureAwait(false);

        // The same request is sent again. This assumes replayable content, which holds here: every request
        // body is a StringContent or JsonContent. A second 401 is returned to the caller.
        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private async Task AuthorizeAsync(HttpRequestMessage request, TokenRequestContext context, CancellationToken cancellationToken)
    {
        // The registered credential caches tokens, so asking on every attempt is cheap.
        var token = await _credential.GetTokenAsync(context, cancellationToken).ConfigureAwait(false);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
    }
}
