namespace Moedim.Mcp.Fabric.Models;

/// <summary>
/// Represents a measure in a semantic model.
/// </summary>
public class MeasureMetadata
{
    /// <summary>
    /// Gets or sets the name of the measure.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets the name of the table that holds the measure.
    /// </summary>
    public string? TableName { get; set; }

    /// <summary>
    /// Gets or sets the description.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Gets or sets the data type.
    /// </summary>
    public string? DataType { get; set; }

    /// <summary>
    /// Gets or sets the format string.
    /// </summary>
    public string? FormatString { get; set; }

    /// <summary>
    /// Gets or sets the display folder.
    /// </summary>
    public string? DisplayFolder { get; set; }

    /// <summary>
    /// Gets or sets the DAX expression; null when not available.
    /// </summary>
    public string? Expression { get; set; }
}
