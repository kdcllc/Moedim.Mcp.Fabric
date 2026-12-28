namespace Moedim.Mcp.Fabric.Services;

/// <summary>
/// Builds escaped DAX identifiers from untrusted names.
/// </summary>
public static class DaxIdentifier
{
    /// <summary>
    /// Returns a quoted table reference.
    /// </summary>
    /// <param name="name">The table name</param>
    /// <returns>The table name in single quotes, with embedded quotes doubled</returns>
    public static string Table(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return "'" + name.Replace("'", "''", StringComparison.Ordinal) + "'";
    }

    /// <summary>
    /// Returns a bracketed column reference.
    /// </summary>
    /// <param name="name">The column name</param>
    /// <returns>The column name in brackets, with embedded closing brackets doubled</returns>
    public static string Column(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";
    }

    /// <summary>
    /// Returns a fully qualified column reference.
    /// </summary>
    /// <param name="table">The table name</param>
    /// <param name="column">The column name</param>
    /// <returns>The quoted table followed by the bracketed column</returns>
    public static string Column(string table, string column) => Table(table) + Column(column);
}
