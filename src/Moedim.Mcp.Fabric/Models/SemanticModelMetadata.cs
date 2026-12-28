namespace Moedim.Mcp.Fabric.Models;

/// <summary>
/// Represents a semantic model (dataset) in Fabric.
/// </summary>
public class SemanticModelMetadata
{
    /// <summary>
    /// Gets or sets the unique identifier of the semantic model.
    /// </summary>
    public string? Id { get; set; }

    /// <summary>
    /// Gets or sets the name of the semantic model.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets the display name of the semantic model.
    /// </summary>
    public string? DisplayName { get; set; }

    /// <summary>
    /// Gets or sets the list of tables in the semantic model.
    /// </summary>
    public List<TableMetadata> Tables { get; set; } = new();

    /// <summary>
    /// Gets or sets the measures in the semantic model.
    /// </summary>
    public List<MeasureMetadata> Measures { get; set; } = new();

    /// <summary>
    /// Gets or sets the relationships in the semantic model.
    /// </summary>
    public List<RelationshipMetadata> Relationships { get; set; } = new();

    /// <summary>
    /// Gets or sets the metadata source: "InfoView" or "PushTables".
    /// </summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets warnings raised while reading metadata.
    /// </summary>
    public List<string> Warnings { get; set; } = new();
}
