namespace Moedim.Mcp.Fabric.Models;

/// <summary>
/// Represents a distinct values result.
/// </summary>
public class DistinctValuesResult
{
    /// <summary>
    /// Gets or sets the name of the table from which distinct values were retrieved.
    /// </summary>
    public string? TableName { get; set; }

    /// <summary>
    /// Gets or sets the name of the column from which distinct values were retrieved.
    /// </summary>
    public string? ColumnName { get; set; }

    /// <summary>
    /// Gets or sets the list of distinct values found in the column.
    /// </summary>
    public List<object?> Values { get; set; } = new();

    /// <summary>
    /// Gets or sets the formatted text representation of the distinct values result.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string FormattedText { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether values were omitted because of the row limit.
    /// </summary>
    public bool Truncated { get; set; }

    /// <summary>
    /// Gets or sets the row limit applied to the query.
    /// </summary>
    public int RowLimit { get; set; }
}
