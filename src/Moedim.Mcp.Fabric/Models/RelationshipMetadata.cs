namespace Moedim.Mcp.Fabric.Models;

/// <summary>
/// Represents a relationship between two tables in a semantic model.
/// </summary>
public class RelationshipMetadata
{
    /// <summary>
    /// Gets or sets the source table.
    /// </summary>
    public string? FromTable { get; set; }

    /// <summary>
    /// Gets or sets the source column.
    /// </summary>
    public string? FromColumn { get; set; }

    /// <summary>
    /// Gets or sets the target table.
    /// </summary>
    public string? ToTable { get; set; }

    /// <summary>
    /// Gets or sets the target column.
    /// </summary>
    public string? ToColumn { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the relationship is active.
    /// </summary>
    public bool IsActive { get; set; }

    /// <summary>
    /// Gets or sets the cross filtering behavior.
    /// </summary>
    public string? CrossFilteringBehavior { get; set; }

    /// <summary>
    /// Gets or sets the cardinality.
    /// </summary>
    public string? Cardinality { get; set; }
}
