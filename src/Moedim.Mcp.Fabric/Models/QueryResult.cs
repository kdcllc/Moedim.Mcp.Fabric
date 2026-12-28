namespace Moedim.Mcp.Fabric.Models;

/// <summary>
/// Represents the result of a query execution.
/// </summary>
public class QueryResult
{
    /// <summary>
    /// Gets or sets the list of rows returned by the query.
    /// Each row is represented as a dictionary of column names to values.
    /// </summary>
    public List<Dictionary<string, object?>> Rows { get; set; } = new();

    /// <summary>
    /// Gets or sets the list of column names in the query result.
    /// </summary>
    public List<string> Columns { get; set; } = new();

    /// <summary>
    /// Gets or sets the formatted text representation of the query result.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string FormattedText { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether rows were omitted because of the row limit.
    /// </summary>
    public bool Truncated { get; set; }

    /// <summary>
    /// Gets or sets the row limit applied to the query.
    /// </summary>
    public int RowLimit { get; set; }

    /// <summary>
    /// Gets or sets the problems found while reading the response that did not prevent returning the result.
    /// </summary>
    public List<string> Warnings { get; set; } = new();
}
