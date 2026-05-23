namespace Aurl;

public sealed class AurlReadOptions
{
    public bool Raw { get; set; }

    public bool IncludeMetadata { get; set; }

    public bool Inline { get; set; }

    public int InlineMaxChars { get; set; } = 350;

    public int InlineMaxWords { get; set; } = 60;

    public int MaxInline { get; set; } = 5;

    public int ThumbnailMaxWords { get; set; } = 20;

    public int ThumbnailMaxChars { get; set; } = 100;

    public int MaxThumbnails { get; set; } = 20;

    public int MaxInlineThumbnails { get; set; } = 5;

    public static AurlReadOptions FromReference(AurlReference reference)
    {
        var options = new AurlReadOptions();
        options.ApplyQuery(reference);
        return options;
    }

    public AurlReadOptions Clone()
    {
        return new AurlReadOptions
        {
            Raw = Raw,
            IncludeMetadata = IncludeMetadata,
            Inline = Inline,
            InlineMaxChars = InlineMaxChars,
            InlineMaxWords = InlineMaxWords,
            MaxInline = MaxInline,
            ThumbnailMaxWords = ThumbnailMaxWords,
            ThumbnailMaxChars = ThumbnailMaxChars,
            MaxThumbnails = MaxThumbnails,
            MaxInlineThumbnails = MaxInlineThumbnails
        };
    }

    public void ApplyQuery(AurlReference reference)
    {
        Raw = QueryBool(reference, "raw", Raw);
        IncludeMetadata = QueryBool(reference, "metadata", IncludeMetadata);
        Inline = QueryBool(reference, "inline", Inline);
        InlineMaxChars = QueryInt(reference, ["inlineMaxChars", "inline-max-chars"], InlineMaxChars);
        InlineMaxWords = QueryInt(reference, ["inlineMaxWords", "inline-max-words"], InlineMaxWords);
        MaxInline = QueryInt(reference, ["maxInline", "max-inline"], MaxInline);
        ThumbnailMaxChars = QueryInt(reference, ["thumbnailMaxChars", "thumbnail-max-chars"], ThumbnailMaxChars);
        ThumbnailMaxWords = QueryInt(reference, ["thumbnailMaxWords", "thumbnail-max-words"], ThumbnailMaxWords);
        MaxThumbnails = QueryInt(reference, ["maxThumbnails", "max-thumbnails"], MaxThumbnails);
        MaxInlineThumbnails = QueryInt(reference, ["maxInlineThumbnails", "max-inline-thumbnails"], MaxInlineThumbnails);
    }

    private static bool QueryBool(AurlReference reference, string name, bool fallback)
    {
        if (!reference.Query.TryGetValue(name, out var values) || values.Count == 0)
        {
            return fallback;
        }

        return values[^1].ToLowerInvariant() switch
        {
            "1" or "true" or "yes" or "on" => true,
            "0" or "false" or "no" or "off" => false,
            _ => fallback
        };
    }

    private static int QueryInt(AurlReference reference, string name, int fallback)
    {
        if (!reference.Query.TryGetValue(name, out var values) ||
            values.Count == 0 ||
            !int.TryParse(values[^1], out var value) ||
            value < 0)
        {
            return fallback;
        }

        return value;
    }

    private static int QueryInt(AurlReference reference, string[] names, int fallback)
    {
        foreach (var name in names)
        {
            var value = QueryInt(reference, name, fallback);
            if (value != fallback || reference.Query.ContainsKey(name))
            {
                return value;
            }
        }

        return fallback;
    }
}
