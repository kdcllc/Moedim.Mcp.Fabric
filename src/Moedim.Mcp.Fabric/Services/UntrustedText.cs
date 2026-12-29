using System.Globalization;

namespace Moedim.Mcp.Fabric.Services;

/// <summary>
/// The single owner of the untrusted-data delimiters and cell sanitizing.
/// Model and workspace text can be written by anyone with edit rights, so it is delimited as data.
/// </summary>
internal static class UntrustedText
{
    public const string Open = "<<<FABRIC_DATA (untrusted)";
    public const string Close = "FABRIC_DATA>>>";

    /// <summary>Joins the lines and wraps them in the data delimiters.</summary>
    public static string Delimit(IEnumerable<string> lines)
        => string.Join("\n", lines.Prepend(Open).Append(Close));

    /// <summary>
    /// Renders one value on a single line, truncated and unable to forge a delimiter.
    /// </summary>
    public static string Cell(object? value, int maxCellLength)
    {
        var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;

        // Bound the work done on huge input. What is kept still exceeds the cap, so it is marked as cut.
        var keep = Math.Max(maxCellLength, 0) * 4L;
        if (text.Length > keep)
        {
            text = text[..(int)keep];
        }

        text = text.ReplaceLineEndings(" ");
        text = Defang(Defang(text, "<<<", "< < <"), ">>>", "> > >");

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

    // One pass is not enough: "<<<<<" becomes "< < <<<". Every pass adds spaces, so the loop ends.
    private static string Defang(string text, string run, string spaced)
    {
        while (text.Contains(run, StringComparison.Ordinal))
        {
            text = text.Replace(run, spaced, StringComparison.Ordinal);
        }

        return text;
    }
}
