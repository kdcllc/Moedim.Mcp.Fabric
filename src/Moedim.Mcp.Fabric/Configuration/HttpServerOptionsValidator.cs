using System.Net;
using Microsoft.Extensions.Options;

namespace Moedim.Mcp.Fabric.Configuration;

/// <summary>
/// Validates <see cref="HttpServerOptions"/> together with the authentication posture.
/// </summary>
public sealed class HttpServerOptionsValidator : IValidateOptions<HttpServerOptions>
{
    private readonly IOptions<FabricAuthOptions> _authOptions;

    /// <summary>
    /// Initializes a new instance of the <see cref="HttpServerOptionsValidator"/> class.
    /// </summary>
    /// <param name="authOptions">The authentication options.</param>
    public HttpServerOptionsValidator(IOptions<FabricAuthOptions> authOptions)
    {
        _authOptions = authOptions;
    }

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, HttpServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (!IsKnownBindAddress(options))
        {
            failures.Add($"Http:BindAddress '{options.BindAddress}' must be localhost, an IP address, '*' or 'any'");
        }
        else if (!options.IsLoopbackBind())
        {
            if (!_authOptions.Value.Enabled)
            {
                failures.Add($"Http:BindAddress '{options.BindAddress}' is not loopback; set Authentication:Enabled=true to expose the server");
            }

            if (!options.AllowedHosts.Any(host => !string.IsNullOrWhiteSpace(host)))
            {
                failures.Add("Http:AllowedHosts is required when Http:BindAddress is not loopback");
            }
        }

        if (!string.IsNullOrEmpty(options.PublicBaseUrl) && !TryParseHttpUri(options.PublicBaseUrl, out _))
        {
            failures.Add("Http:PublicBaseUrl must be an absolute http or https URI");
        }

        foreach (var origin in options.AllowedOrigins)
        {
            if (!IsHttpOrigin(origin))
            {
                failures.Add($"Http:AllowedOrigins entry '{origin}' must be an absolute http or https origin");
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool IsKnownBindAddress(HttpServerOptions options)
        => options.IsLoopbackBind()
            || options.BindAddress is "0.0.0.0" or "*"
            || string.Equals(options.BindAddress, "any", StringComparison.OrdinalIgnoreCase)
            || IPAddress.TryParse(options.BindAddress, out _);

    private static bool TryParseHttpUri(string? value, out Uri? uri)
        => Uri.TryCreate(value, UriKind.Absolute, out uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static bool IsHttpOrigin(string? value)
        => TryParseHttpUri(value, out var uri)
            && uri!.AbsolutePath == "/"
            && uri.Query.Length == 0
            && uri.Fragment.Length == 0
            && uri.UserInfo.Length == 0;
}
