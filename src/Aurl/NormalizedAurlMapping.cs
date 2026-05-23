namespace Aurl;

internal sealed class NormalizedAurlMapping
{
    public required string Type { get; init; }

    public required string Key { get; init; }

    public required string? Auth { get; init; }

    public required bool Read { get; init; }

    public required bool Write { get; set; }

    public string? Root { get; set; }

    public string? FilePath { get; set; }

    public string Text { get; set; } = string.Empty;

    public string? Url { get; set; }

    public AurlResolvedMapping ToPublicMapping() => new(Type, Key, Auth);
}
