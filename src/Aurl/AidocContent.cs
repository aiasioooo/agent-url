namespace Aurl;

public sealed class AidocContent
{
    public required AidocMetadata Metadata { get; init; }

    public required string Content { get; init; }

    public required bool HasMetadata { get; init; }
}
