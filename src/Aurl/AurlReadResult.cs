namespace Aurl;

public sealed class AurlReadResult
{
    public required string Href { get; init; }

    public required string Content { get; init; }

    public required bool Raw { get; init; }

    public required bool Processed { get; init; }

    public required bool HasMetadata { get; init; }

    public required AidocMetadata Metadata { get; init; }
}
