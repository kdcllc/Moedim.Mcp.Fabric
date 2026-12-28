using System.Security.Cryptography.X509Certificates;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Client;
using Microsoft.Identity.Web;
using Microsoft.Identity.Web.TokenCacheProviders.InMemory;
using Moedim.Mcp.Fabric.Configuration;

namespace Moedim.Mcp.Fabric.Services.Http;

/// <summary>
/// <see cref="IOnBehalfOfClient"/> over one MSAL confidential client. Register it as a singleton so that
/// MSAL's token cache, which is partitioned per user assertion, is shared between requests.
/// </summary>
public sealed class MsalOnBehalfOfClient : IOnBehalfOfClient
{
    private const string TokenExchangeScope = "api://AzureADTokenExchange/.default";

    private readonly IConfidentialClientApplication _application;

    /// <summary>
    /// Initializes a new instance of the <see cref="MsalOnBehalfOfClient"/> class.
    /// </summary>
    /// <param name="options">The authentication options</param>
    public MsalOnBehalfOfClient(IOptions<FabricAuthOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _application = CreateApplication(options.Value);
    }

    /// <inheritdoc />
    public async Task<AccessToken> AcquireTokenOnBehalfOfAsync(
        string userAssertion,
        IReadOnlyList<string> scopes,
        bool forceRefresh,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userAssertion);
        ArgumentNullException.ThrowIfNull(scopes);

        // MSAL exceptions propagate unchanged so the caller can map them to a response.
        var result = await _application
            .AcquireTokenOnBehalfOf(scopes, new UserAssertion(userAssertion))
            .WithForceRefresh(forceRefresh)
            .ExecuteAsync(cancellationToken)
            .ConfigureAwait(false);

        return ToAccessToken(result);
    }

    /// <summary>
    /// Maps an MSAL result to the Azure token type.
    /// </summary>
    internal static AccessToken ToAccessToken(AuthenticationResult result)
        => new(result.AccessToken, result.ExpiresOn);

    /// <summary>
    /// Computes the bounds of the user token cache.
    /// </summary>
    internal static (long SizeLimitBytes, TimeSpan AbsoluteExpiration) GetTokenCacheLimits(FabricAuthOptions options)
        => (options.TokenCacheSizeLimitMb * 1024L * 1024L, TimeSpan.FromMinutes(options.TokenCacheExpirationMinutes));

    private static IConfidentialClientApplication CreateApplication(FabricAuthOptions options)
    {
        var builder = ConfidentialClientApplicationBuilder
            .Create(options.ClientId)
            .WithAuthority(options.GetAuthority());

        var hasSecret = !string.IsNullOrWhiteSpace(options.ClientSecret);
        var hasCertificate = !string.IsNullOrWhiteSpace(options.ClientCertificatePath);

        if ((hasSecret ? 1 : 0) + (hasCertificate ? 1 : 0) + (options.UseManagedIdentity ? 1 : 0) != 1)
        {
            throw new InvalidOperationException("Exactly one On-Behalf-Of client credential must be configured.");
        }

        if (hasSecret)
        {
            builder.WithClientSecret(options.ClientSecret);
        }
        else if (hasCertificate)
        {
            builder.WithCertificate(X509CertificateLoader.LoadPkcs12FromFile(
                options.ClientCertificatePath!,
                options.ClientCertificatePassword));
        }
        else
        {
            var identity = new ManagedIdentityCredential(string.IsNullOrWhiteSpace(options.ManagedIdentityClientId)
                ? ManagedIdentityId.SystemAssigned
                : ManagedIdentityId.FromUserAssignedClientId(options.ManagedIdentityClientId));

            builder.WithClientAssertion(async (AssertionRequestOptions request) =>
            {
                var token = await identity
                    .GetTokenAsync(new TokenRequestContext([TokenExchangeScope]), request.CancellationToken)
                    .ConfigureAwait(false);
                return token.Token;
            });
        }

        var application = builder.Build();
        var (sizeLimit, expiration) = GetTokenCacheLimits(options);

        application.AddInMemoryTokenCache(services =>
        {
            services.AddMemoryCache(cache => cache.SizeLimit = sizeLimit);
            services.Configure<MsalMemoryTokenCacheOptions>(cache => cache.AbsoluteExpirationRelativeToNow = expiration);
        });

        return application;
    }
}
