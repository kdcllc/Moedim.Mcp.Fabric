using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using Azure.Core;

namespace Moedim.Mcp.Fabric.Services.Http;

/// <summary>
/// HTTP handler that adds a bearer token to each outgoing Fabric request. On a 401 response it evicts the
/// cached token, when the credential implements <see cref="ITokenCacheInvalidator"/>, and resends once.
/// A claims challenge in the response is passed to the credential, which then bypasses its own cache.
/// Without one, a credential that caches internally may return the rejected token again.
/// </summary>
public sealed partial class FabricAuthHandler : DelegatingHandler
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
        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            return response;
        }

        var claims = GetClaimsChallenge(response);
        var invalidator = _credential as ITokenCacheInvalidator;
        if (claims is null && invalidator is null)
        {
            return response;
        }

        response.Dispose();
        invalidator?.Invalidate(context);
        var retryContext = claims is null ? context : new TokenRequestContext([_scope], claims: claims);
        await AuthorizeAsync(request, retryContext, cancellationToken).ConfigureAwait(false);

        // The same request is sent again. This assumes replayable content, which holds here: every request
        // body is a StringContent or JsonContent. A second 401 is returned to the caller.
        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    [GeneratedRegex(@"(?:^|[\s,])claims\s*=\s*""(?<value>[^""]*)""", RegexOptions.IgnoreCase)]
    private static partial Regex ClaimsParameter();

    // Returns the decoded claims of a Bearer challenge, or null when there are none or they are not base64.
    private static string? GetClaimsChallenge(HttpResponseMessage response)
    {
        foreach (var challenge in response.Headers.WwwAuthenticate)
        {
            if (!string.Equals(challenge.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var match = ClaimsParameter().Match(challenge.Parameter ?? string.Empty);
            if (!match.Success)
            {
                continue;
            }

            // Accept both base64 alphabets, with or without padding.
            var encoded = match.Groups["value"].Value.Replace('-', '+').Replace('_', '/').TrimEnd('=');
            encoded = encoded.PadRight((encoded.Length + 3) / 4 * 4, '=');
            var buffer = new byte[encoded.Length];
            if (Convert.TryFromBase64String(encoded, buffer, out var written) && written > 0)
            {
                return Encoding.UTF8.GetString(buffer, 0, written);
            }
        }

        return null;
    }

    private async Task AuthorizeAsync(HttpRequestMessage request, TokenRequestContext context, CancellationToken cancellationToken)
    {
        // The registered credential caches tokens, so asking on every attempt is cheap.
        var token = await _credential.GetTokenAsync(context, cancellationToken).ConfigureAwait(false);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
    }
}
