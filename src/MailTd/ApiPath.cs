using System.Globalization;

namespace MailTd;

internal static class ApiPath
{
    public static string Segment(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value is "." or "..")
            throw new ArgumentException("Invalid path segment.", nameof(value));
        return value == "*" ? value : Uri.EscapeDataString(value);
    }

    public static string Query(string path, params (string Key, object? Value)[] parameters)
    {
        var result = new System.Text.StringBuilder(path);
        foreach (var (name, value) in parameters)
        {
            if (value is null) continue;
            string text = value is bool flag
                ? (flag ? "true" : "false")
                : Convert.ToString(value, CultureInfo.InvariantCulture)!;
            result.Append(result.Length == path.Length ? '?' : '&')
                .Append(name).Append('=').Append(Uri.EscapeDataString(text));
        }
        return result.ToString();
    }
}
