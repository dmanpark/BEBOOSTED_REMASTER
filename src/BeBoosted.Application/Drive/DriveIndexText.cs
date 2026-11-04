namespace BeBoosted.Application.Drive;

/// <summary>Builds the searchable text for a linked Drive file.</summary>
public static class DriveIndexText
{
    public const int MaxTextLength = 1_048_576;

    public static string Build(string title, string? path, string? text)
    {
        var parts = new List<string> { title };
        if (path is not null)
        {
            parts.Add(path);
        }

        if (text is not null)
        {
            parts.Add(Cap(text));
        }

        return string.Join('\n', parts);
    }

    /// <summary>Cuts at the last line break at or before the limit, or hard at the limit when there is none.</summary>
    public static string Cap(string text)
    {
        if (text.Length <= MaxTextLength)
        {
            return text;
        }

        var cut = text.LastIndexOf('\n', MaxTextLength);
        return cut >= 0 ? text[..cut] : text[..MaxTextLength];
    }
}
