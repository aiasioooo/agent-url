namespace Aurl;

public sealed class AurlMapping
{
    public string? Type { get; init; }

    public string? Path { get; init; }

    public string? Auth { get; init; }

    public string? Target { get; init; }

    public string? Text { get; set; }

    public string? Url { get; init; }

    public bool? Read { get; init; }

    public bool? Write { get; init; }
}
