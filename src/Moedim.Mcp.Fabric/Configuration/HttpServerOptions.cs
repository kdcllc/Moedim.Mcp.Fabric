using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace Moedim.Mcp.Fabric.Configuration;

/// <summary>
/// Strongly typed configuration for the HTTP transport.
/// </summary>
public sealed class HttpServerOptions
{
    /// <summary>
    /// The configuration section name.
    /// </summary>
    public const string SectionName = "Http";

    /// <summary>
    /// Gets or sets the address the server binds to. Default: localhost.
    /// </summary>
    public string BindAddress { get; set; } = "localhost";

    /// <summary>
    /// Gets or sets the accepted Host header names. Required for a non-loopback bind.
    /// </summary>
    public string[] AllowedHosts { get; set; } = [];

    /// <summary>
    /// Gets or sets the accepted Origin header values.
    /// </summary>
    public string[] AllowedOrigins { get; set; } = [];

    /// <summary>
    /// Gets or sets the externally visible base URL, for example behind a reverse proxy.
    /// </summary>
    public string? PublicBaseUrl { get; set; }

    /// <summary>
    /// Gets or sets whether forwarded headers from a proxy are trusted. Default: false.
    /// </summary>
    public bool TrustForwardedHeaders { get; set; }

    /// <summary>
    /// Gets or sets the IP addresses of the proxies whose forwarded headers are trusted.
    /// </summary>
    public string[] KnownProxies { get; set; } = [];

    /// <summary>
    /// Gets or sets the CIDR networks of the proxies whose forwarded headers are trusted. When this and
    /// <see cref="KnownProxies"/> are both empty, forwarded headers from any source are trusted.
    /// </summary>
    public string[] KnownNetworks { get; set; } = [];

    /// <summary>
    /// Gets whether <see cref="BindAddress"/> is a loopback name or address.
    /// </summary>
    /// <returns>True for localhost, 127.0.0.1, ::1, [::1] and a blank value, which means localhost.</returns>
    public bool IsLoopbackBind()
        => string.IsNullOrWhiteSpace(BindAddress)
            || BindAddress.ToUpperInvariant() is "LOCALHOST" or "127.0.0.1" or "::1" or "[::1]";

    // Stricter than IPAddress.TryParse, which also reads short and octal forms ("1", "10.1") and drops a port.
    internal static bool TryParseIpAddress(string? value, out IPAddress? address)
    {
        if (!IPAddress.TryParse(value, out address))
        {
            return false;
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6
            ? !value!.StartsWith('[') || value.EndsWith(']')
            : string.Equals(address.ToString(), value, StringComparison.Ordinal);
    }

    internal static bool TryParseNetwork(string? value, out IPNetwork network)
    {
        network = default;
        var parts = value?.Split('/');

        return parts is { Length: 2 }
            && TryParseIpAddress(parts[0], out _)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out _)
            && IPNetwork.TryParse(value, out network);
    }
}
