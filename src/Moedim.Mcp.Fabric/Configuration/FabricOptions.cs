using System.ComponentModel.DataAnnotations;

namespace Moedim.Mcp.Fabric.Configuration;

/// <summary>
/// Strongly typed configuration for connecting to Microsoft Fabric workspaces and datasets.
/// </summary>
public sealed class FabricOptions
{
    /// <summary>
    /// Gets or sets the Fabric workspace ID.
    /// Required to identify the workspace containing semantic models.
    /// </summary>
    [Required(ErrorMessage = "Fabric:WorkspaceId is required")]
    public required string WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the default dataset (semantic model) ID.
    /// Optional; can be overridden per query.
    /// </summary>
    public string? DefaultDatasetId { get; set; }

    /// <summary>
    /// Gets or sets the base URL for the Fabric REST API.
    /// Default: https://api.powerbi.com/v1.0/myorg
    /// </summary>
    [Url(ErrorMessage = "Fabric:ApiBaseUrl must be a valid URL")]
    public string ApiBaseUrl { get; set; } = "https://api.powerbi.com/v1.0/myorg";

    /// <summary>
    /// Gets or sets the HTTP timeout in seconds for API requests.
    /// Default: 30 seconds
    /// </summary>
    [Range(1, 300, ErrorMessage = "Fabric:HttpTimeoutSeconds must be between 1 and 300")]
    public int HttpTimeoutSeconds { get; set; } = 30;

    /// <summary>
    /// Gets or sets the endpoint used to execute DAX queries. Default: Arrow.
    /// </summary>
    [Range((int)FabricQueryEndpoint.Arrow, (int)FabricQueryEndpoint.Json, ErrorMessage = "Fabric:QueryEndpoint must be Arrow or Json")]
    public FabricQueryEndpoint QueryEndpoint { get; set; } = FabricQueryEndpoint.Arrow;

    /// <summary>
    /// Gets or sets the maximum number of rows returned by a query. Default: 500.
    /// </summary>
    [Range(1, 100000, ErrorMessage = "Fabric:MaxRows must be between 1 and 100000")]
    public int MaxRows { get; set; } = 500;

    /// <summary>
    /// Gets or sets the maximum length of a formatted cell value. Default: 500.
    /// </summary>
    [Range(16, 100000, ErrorMessage = "Fabric:MaxCellLength must be between 16 and 100000")]
    public int MaxCellLength { get; set; } = 500;

    /// <summary>
    /// Gets or sets the timeout in seconds for DAX queries. Default: 120.
    /// </summary>
    [Range(1, 3600, ErrorMessage = "Fabric:QueryTimeoutSeconds must be between 1 and 3600")]
    public int QueryTimeoutSeconds { get; set; } = 120;

    /// <summary>
    /// Gets or sets the base URL for the Fabric Core REST API. Default: https://api.fabric.microsoft.com/v1
    /// </summary>
    [Url(ErrorMessage = "Fabric:FabricApiBaseUrl must be a valid URL")]
    public string FabricApiBaseUrl { get; set; } = "https://api.fabric.microsoft.com/v1";
}
