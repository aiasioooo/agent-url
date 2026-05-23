namespace Aurl;

public sealed class AurlReference
{
    public required string? Auth { get; init; }

    public required string Path { get; init; }

    public required IReadOnlyDictionary<string, IReadOnlyList<string>> Query { get; init; }

    public required string QueryString { get; init; }

    public required string Fragment { get; init; }

    public required bool IsLocal { get; init; }

    public required string Href { get; init; }
}
