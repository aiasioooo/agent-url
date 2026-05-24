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

    public int MaxInlineThumbnails { get; set; }

    public int MaxLinkInspections { get; set; } = 50;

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
            MaxInlineThumbnails = MaxInlineThumbnails,
            MaxLinkInspections = MaxLinkInspections
        };
    }
}
