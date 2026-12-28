namespace Moedim.Mcp.Fabric.Configuration;

/// <summary>
/// The REST endpoint used to execute DAX queries.
/// </summary>
public enum FabricQueryEndpoint
{
    /// <summary>
    /// The endpoint returning Apache Arrow results.
    /// </summary>
    Arrow,

    /// <summary>
    /// The Power BI executeQueries endpoint returning JSON results.
    /// </summary>
    Json
}
