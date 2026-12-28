using Azure.Core;

namespace Moedim.Mcp.Fabric.Services.Http;

/// <summary>
/// HTTP handler for authenticating Fabric requests. Currently passes requests through unchanged.
/// </summary>
public sealed class FabricAuthHandler : DelegatingHandler
{
    /// <summary>
    /// Initializes a new instance of the <see cref="FabricAuthHandler"/> class.
    /// </summary>
    /// <param name="credential">The token credential</param>
    /// <param name="scope">The token scope</param>
    public FabricAuthHandler(TokenCredential credential, string scope)
    {
        ArgumentNullException.ThrowIfNull(credential);
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
    }

    /// <inheritdoc />
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => base.SendAsync(request, cancellationToken);
}
