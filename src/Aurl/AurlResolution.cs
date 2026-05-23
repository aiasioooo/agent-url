namespace Aurl;

public sealed class AurlResolution
{
    internal AurlResolution(
        AurlReference reference,
        NormalizedAurlMapping mapping,
        string suffix,
        bool exact,
        string? filePath,
        string? url)
    {
        Reference = reference;
        Mapping = mapping.ToPublicMapping();
        Suffix = suffix;
        Exact = exact;
        Readable = mapping.Read;
        Writable = mapping.Write;
        FilePath = filePath;
        Url = url;
    }

    public AurlReference Reference { get; }

    public AurlResolvedMapping Mapping { get; }

    public string Suffix { get; }

    public bool Exact { get; }

    public bool Readable { get; }

    public bool Writable { get; }

    public string? FilePath { get; }

    public string? Url { get; }
}

public sealed class AurlResolvedMapping
{
    internal AurlResolvedMapping(string type, string key, string? auth)
    {
        Type = type;
        Key = key;
        Auth = auth;
    }

    public string Type { get; }

    public string Key { get; }

    public string? Auth { get; }
}
