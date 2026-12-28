using System.Globalization;
using Moedim.Mcp.Fabric.Models;

namespace Moedim.Mcp.Fabric.Services;

/// <summary>
/// Renders query data as capped, delimited text. The data is untrusted model content.
/// </summary>
public static class QueryResultFormatter
{
    private const string Open = "<<<FABRIC_DATA (untrusted)";
    private const string Close = "FABRIC_DATA>>>";

    /// <summary>
    /// Renders a header line and pipe-delimited rows between data delimiters, followed by any notices.
    /// </summary>
    /// <param name="result">The already capped query result</param>
    /// <param name="maxCellLength">The longest cell to emit, including the ellipsis</param>
    /// <returns>The formatted text</returns>
    public static string Format(QueryResult result, int maxCellLength)
    {
        ArgumentNullException.ThrowIfNull(result);
        var lines = new List<string>();
        if (result.Rows.Count == 0 && result.Columns.Count == 0)
        {
            lines.Add("No results");
        }
        else
        {
            lines.Add(Open);
            lines.Add(string.Join(" | ", result.Columns.Select(column => Cell(column, maxCellLength))));
            lines.AddRange(result.Rows.Select(row => string.Join(
                " | ",
                result.Columns.Select(column => Cell(row.GetValueOrDefault(column), maxCellLength)))));
            lines.Add(Close);

            // Outside the delimiters, so model data cannot pass for it.
            if (result.Rows.Count == 0)
            {
                lines.Add("(no rows)");
            }

            if (result.Truncated)
            {
                lines.Add(TruncationLine(result.Rows.Count));
            }
        }

        lines.AddRange(result.Warnings.Select(warning => $"[warning: {warning}]"));

        return string.Join("\n", lines);
    }

    /// <summary>
    /// Renders the distinct values of a column between data delimiters.
    /// </summary>
    /// <param name="label">The column the values belong to</param>
    /// <param name="values">The already capped values</param>
    /// <param name="truncated">Whether more values exist than were returned</param>
    /// <param name="maxCellLength">The longest value to emit, including the ellipsis</param>
    /// <returns>The formatted text</returns>
    public static string FormatValues(string label, IReadOnlyList<object?> values, bool truncated, int maxCellLength)
    {
        ArgumentNullException.ThrowIfNull(values);
        var lines = new List<string>
        {
            $"{Cell(label, maxCellLength)}:",
            Open,
            string.Join(", ", values.Select(value => value is null ? "NULL" : Cell(value, maxCellLength))),
            Close
        };

        if (truncated)
        {
            lines.Add(TruncationLine(values.Count));
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    /// Renders one value on a single line, truncated and unable to forge a delimiter.
    /// </summary>
    /// <param name="value">The value to render</param>
    /// <param name="maxCellLength">The longest text to emit, including the ellipsis</param>
    /// <returns>The cell text</returns>
    public static string Cell(object? value, int maxCellLength)
    {
        var text = (Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty)
            .ReplaceLineEndings(" ")
            .Replace("<<<", "< < <", StringComparison.Ordinal)
            .Replace(">>>", "> > >", StringComparison.Ordinal);

        if (text.Length <= maxCellLength)
        {
            return text;
        }

        var length = Math.Max(maxCellLength - 1, 0);

        // Never split a surrogate pair.
        if (length > 0 && char.IsHighSurrogate(text[length - 1]))
        {
            length--;
        }

        return text[..length] + "…";
    }

    private static string TruncationLine(int rows)
        => $"[truncated: showing first {rows} rows; refine the query or raise Fabric:MaxRows]";
}
