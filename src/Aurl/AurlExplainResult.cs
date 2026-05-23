namespace Aurl;

public sealed class AurlExplainResult
{
    public required string Href { get; init; }

    public required string? Auth { get; init; }

    public required string Path { get; init; }

    public required string Type { get; init; }

    public required string Mapping { get; init; }

    public required bool Exact { get; init; }

    public required bool Readable { get; init; }

    public required bool Writable { get; init; }

    public string? FilePath { get; init; }

    public string? Url { get; init; }
}

public sealed class AurlWriteResult
{
    public required string Type { get; init; }

    public string? Path { get; init; }

    public string? FilePath { get; init; }
}

public sealed class AurlDeleteResult
{
    public required string Type { get; init; }

    public required bool Deleted { get; init; }

    public string? Path { get; init; }

    public string? FilePath { get; init; }
}
