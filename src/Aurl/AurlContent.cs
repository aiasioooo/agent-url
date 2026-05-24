namespace Aurl;

public sealed class AurlContent
{
    public required AurlMetadata Metadata { get; init; }

    public required string Content { get; init; }

    public required bool HasMetadata { get; init; }
}
