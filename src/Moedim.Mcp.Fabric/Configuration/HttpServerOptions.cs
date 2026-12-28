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
    /// Gets whether <see cref="BindAddress"/> is a loopback name or address.
    /// </summary>
    /// <returns>True for localhost, 127.0.0.1, ::1 and [::1].</returns>
    public bool IsLoopbackBind()
        => BindAddress.ToUpperInvariant() is "LOCALHOST" or "127.0.0.1" or "::1" or "[::1]";
}
