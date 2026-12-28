using System.Text.Json;
using System.Text.RegularExpressions;

namespace Moedim.Mcp.Fabric.Services.Query;

/// <summary>
/// Turns raw query errors into messages that are safe to return to a client.
/// </summary>
public static partial class DaxErrorSanitizer
{
    private const int MaxLength = 1000;

    /// <summary>
    /// Extracts the human readable message from a raw error, removes URLs and tokens, and limits its length.
    /// </summary>
    /// <param name="raw">An error message or a Power BI error JSON document</param>
    /// <returns>The sanitized message, at most 1000 characters</returns>
    public static string Sanitize(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "Query failed";
        }

        var message = ExtractMessage(raw) ?? raw;
        message = BearerPattern().Replace(message, "[token removed]");
        message = JwtPattern().Replace(message, "[token removed]");
        message = UrlPattern().Replace(message, "[url removed]");

        return message.Length > MaxLength ? message[..MaxLength] : message;
    }

    private static string? ExtractMessage(string raw)
    {
        try
        {
            using var document = JsonDocument.Parse(raw);
            if (!TryGetObject(document.RootElement, "error", out var error))
            {
                return null;
            }

            // The service names the property "pbi.error"; a nested "pbi" object is accepted as well.
            if ((TryGetObject(error, "pbi.error", out var pbiError)
                    || (TryGetObject(error, "pbi", out var pbi) && TryGetObject(pbi, "error", out pbiError)))
                && pbiError.TryGetProperty("details", out var details)
                && details.ValueKind == JsonValueKind.Array)
            {
                var values = new List<string>();
                foreach (var item in details.EnumerateArray())
                {
                    if (TryGetObject(item, "detail", out var detail)
                        && detail.TryGetProperty("value", out var value)
                        && value.ValueKind == JsonValueKind.String)
                    {
                        values.Add(value.GetString()!);
                    }
                }

                if (values.Count > 0)
                {
                    return string.Join(" ", values);
                }
            }

            return error.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String
                ? message.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryGetObject(JsonElement element, string name, out JsonElement value)
    {
        value = default;
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out value)
            && value.ValueKind == JsonValueKind.Object;
    }

    [GeneratedRegex(@"Bearer\s+[A-Za-z0-9._~+/\-]+=*", RegexOptions.IgnoreCase)]
    private static partial Regex BearerPattern();

    [GeneratedRegex(@"eyJ[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]*")]
    private static partial Regex JwtPattern();

    [GeneratedRegex(@"\b[a-z][a-z0-9+.\-]*://[^\s""'<>]+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlPattern();
}
