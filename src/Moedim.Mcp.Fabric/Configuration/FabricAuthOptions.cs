using System.ComponentModel.DataAnnotations;

namespace Moedim.Mcp.Fabric.Configuration;

/// <summary>
/// Strongly typed configuration for incoming token validation and the On-Behalf-Of exchange (single tenant).
/// </summary>
public sealed class FabricAuthOptions
{
    /// <summary>
    /// The configuration section name.
    /// </summary>
    public const string SectionName = "Authentication";

    /// <summary>
    /// Gets or sets whether incoming requests must carry a valid bearer token. Default: false.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Gets or sets the Microsoft Entra ID instance. Default: https://login.microsoftonline.com/
    /// </summary>
    public string Instance { get; set; } = "https://login.microsoftonline.com/";

    /// <summary>
    /// Gets or sets the v1.0 token issuer accepted outside the public cloud. When null, v1.0 tokens are rejected there.
    /// Ignored for the public cloud, whose v1.0 issuer is derived from <see cref="TenantId"/>.
    /// </summary>
    public string? V1Issuer { get; set; }

    /// <summary>
    /// Gets or sets the tenant ID (GUID). Required when <see cref="Enabled"/> is true.
    /// </summary>
    public string? TenantId { get; set; }

    /// <summary>
    /// Gets or sets the application (client) ID. Required when <see cref="Enabled"/> is true.
    /// </summary>
    public string? ClientId { get; set; }

    /// <summary>
    /// Gets or sets the expected token audience. When null, api://{ClientId} is used.
    /// </summary>
    public string? Audience { get; set; }

    /// <summary>
    /// Gets or sets the delegated scope the incoming token's scp claim must contain. Default: access_as_user.
    /// </summary>
    public string Scope { get; set; } = "access_as_user";

    /// <summary>
    /// Gets or sets the client secret. Supply it through user secrets or a secret store only.
    /// </summary>
    public string? ClientSecret { get; set; }

    /// <summary>
    /// Gets or sets the path of the client certificate.
    /// </summary>
    public string? ClientCertificatePath { get; set; }

    /// <summary>
    /// Gets or sets the password of the client certificate.
    /// </summary>
    public string? ClientCertificatePassword { get; set; }

    /// <summary>
    /// Gets or sets whether a managed identity federated assertion is the client credential. Default: false.
    /// </summary>
    public bool UseManagedIdentity { get; set; }

    /// <summary>
    /// Gets or sets the user-assigned managed identity client ID. Null selects the system-assigned identity.
    /// </summary>
    public string? ManagedIdentityClientId { get; set; }

    /// <summary>
    /// Gets or sets the size limit of the On-Behalf-Of user token cache in megabytes. Default: 100.
    /// </summary>
    [Range(1, 4096, ErrorMessage = "Authentication:TokenCacheSizeLimitMb must be between 1 and 4096")]
    public int TokenCacheSizeLimitMb { get; set; } = 100;

    /// <summary>
    /// Gets or sets the absolute expiration, relative to now, of user token cache entries in minutes. Default: 60.
    /// </summary>
    [Range(1, 1440, ErrorMessage = "Authentication:TokenCacheExpirationMinutes must be between 1 and 1440")]
    public int TokenCacheExpirationMinutes { get; set; } = 60;

    /// <summary>
    /// Gets the effective token audience.
    /// </summary>
    /// <returns><see cref="Audience"/>, or api://{ClientId} when it is null.</returns>
    public string GetAudience() => Audience ?? $"api://{ClientId}";

    /// <summary>
    /// Gets the token authority for the configured tenant.
    /// </summary>
    /// <returns>The v2.0 authority URL.</returns>
    public string GetAuthority() => $"{Instance.TrimEnd('/')}/{TenantId}/v2.0";

    /// <summary>
    /// Gets the token issuers accepted for the configured tenant.
    /// </summary>
    /// <returns>The v2.0 issuer, followed by the v1.0 issuer when there is one.</returns>
    public IReadOnlyList<string> GetValidIssuers()
    {
        var isPublicCloud = Uri.TryCreate(Instance, UriKind.Absolute, out var instance)
            && string.Equals(instance.Host, "login.microsoftonline.com", StringComparison.OrdinalIgnoreCase);
        var v1Issuer = isPublicCloud ? $"https://sts.windows.net/{TenantId}/" : V1Issuer;

        return string.IsNullOrWhiteSpace(v1Issuer) ? [GetAuthority()] : [GetAuthority(), v1Issuer];
    }
}
