namespace Moedim.Mcp.Fabric.Services.Http;

/// <summary>
/// Names of the registered HTTP clients.
/// </summary>
public static class FabricHttpClientNames
{
    /// <summary>
    /// The Power BI REST API client.
    /// </summary>
    public const string PowerBi = "FabricAPI";

    /// <summary>
    /// The Fabric Core REST API client.
    /// </summary>
    public const string FabricCore = "FabricCoreAPI";

    /// <summary>
    /// The service key of the <see cref="Azure.Core.TokenCredential"/> that authenticates these clients.
    /// </summary>
    public const string OutboundCredentialKey = "fabric-outbound";
}
