using Microsoft.Extensions.Options;

namespace Moedim.Mcp.Fabric.Configuration;

/// <summary>
/// Validates <see cref="FabricAuthOptions"/>. Disabled authentication is always valid.
/// </summary>
public sealed class FabricAuthOptionsValidator : IValidateOptions<FabricAuthOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, FabricAuthOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!options.Enabled)
        {
            return ValidateOptionsResult.Success;
        }

        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.TenantId))
        {
            failures.Add("Authentication:TenantId is required when Authentication:Enabled is true");
        }
        else if (!Guid.TryParse(options.TenantId, out _))
        {
            failures.Add("Authentication:TenantId must be a GUID");
        }

        if (string.IsNullOrWhiteSpace(options.ClientId))
        {
            failures.Add("Authentication:ClientId is required when Authentication:Enabled is true");
        }

        if (!Uri.TryCreate(options.Instance, UriKind.Absolute, out var instance) || instance.Scheme != Uri.UriSchemeHttps)
        {
            failures.Add("Authentication:Instance must be an absolute https URI");
        }

        if (!string.IsNullOrWhiteSpace(options.V1Issuer)
            && (!Uri.TryCreate(options.V1Issuer, UriKind.Absolute, out var issuer) || issuer.Scheme != Uri.UriSchemeHttps))
        {
            failures.Add("Authentication:V1Issuer must be an absolute https URI");
        }

        var credentialSources =
            (string.IsNullOrWhiteSpace(options.ClientSecret) ? 0 : 1)
            + (string.IsNullOrWhiteSpace(options.ClientCertificatePath) ? 0 : 1)
            + (options.UseManagedIdentity ? 1 : 0);

        if (credentialSources != 1)
        {
            failures.Add(
                "Exactly one of Authentication:ClientSecret, Authentication:ClientCertificatePath or "
                + $"Authentication:UseManagedIdentity is required when Authentication:Enabled is true (found {credentialSources})");
        }

        if (options.TokenCacheSizeLimitMb is < 1 or > 4096)
        {
            failures.Add("Authentication:TokenCacheSizeLimitMb must be between 1 and 4096");
        }

        if (options.TokenCacheExpirationMinutes is < 1 or > 1440)
        {
            failures.Add("Authentication:TokenCacheExpirationMinutes must be between 1 and 1440");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
