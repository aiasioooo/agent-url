using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Aurl;

internal sealed partial class AurlContentProcessor(AurlEngine engine, AurlReadOptions options)
{
    private readonly ProcessingState state = new();

    public async Task<string> ProcessAsync(string content, string currentHref, CancellationToken cancellationToken)
    {
        var parsed = AurlContentParser.Parse(content);
        return await ProcessBodyAsync(
            parsed.Content,
            currentHref,
            allowInline: options.Inline,
            insideInline: false,
            cancellationToken);
    }

    private async Task<string> ProcessBodyAsync(
        string content,
        string currentHref,
        bool allowInline,
        bool insideInline,
        CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        var index = 0;

        foreach (Match match in AurlTagRegex().Matches(content))
        {
            builder.Append(await ProcessBareAurlsAsync(
                content[index..match.Index],
                currentHref,
                allowInline,
                insideInline,
                cancellationToken));

            var inner = match.Groups["selfref"].Success
                ? match.Groups["selfref"].Value.Trim()
                : match.Groups["ref"].Value.Trim();
            builder.Append(await TryExpandLinkAsync(
                match.Value,
                inner,
                currentHref,
                allowInline,
                insideInline,
                emitUrlTag: true,
                selfClosingUrlTag: match.Groups["selfref"].Success,
                cancellationToken));
            index = match.Index + match.Length;
        }

        builder.Append(await ProcessBareAurlsAsync(
            content[index..],
            currentHref,
            allowInline,
            insideInline,
            cancellationToken));

        return builder.ToString();
    }

    private async Task<string> ProcessBareAurlsAsync(
        string content,
        string currentHref,
        bool allowInline,
        bool insideInline,
        CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        var index = 0;

        foreach (Match match in ExplicitAurlUrlRegex().Matches(content))
        {
            var raw = match.Value;
            var trimmed = TrimTrailingPunctuation(raw);

            builder.Append(content[index..match.Index]);
            builder.Append(await TryExpandLinkAsync(
                trimmed,
                trimmed,
                currentHref,
                allowInline,
                insideInline,
                emitUrlTag: false,
                selfClosingUrlTag: false,
                cancellationToken));
            builder.Append(raw[trimmed.Length..]);

            index = match.Index + match.Length;
        }

        builder.Append(content[index..]);
        return builder.ToString();
    }

    private async Task<string> TryExpandLinkAsync(
        string original,
        string referenceText,
        string currentHref,
        bool allowInline,
        bool insideInline,
        bool emitUrlTag,
        bool selfClosingUrlTag,
        CancellationToken cancellationToken)
    {
        if (state.LinkInspectionCount >= options.MaxLinkInspections)
        {
            return original;
        }

        state.LinkInspectionCount++;

        AurlReference reference;
        try
        {
            reference = ResolveLinkReference(referenceText, currentHref, allowRelative: emitUrlTag);
        }
        catch (AurlException)
        {
            return original;
        }

        string raw;
        try
        {
            raw = await engine.ReadRawAsync(reference, cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return original;
        }

        AurlContent parsed;
        try
        {
            parsed = AurlContentParser.Parse(raw);
        }
        catch (AurlException)
        {
            return original;
        }

        var compactReference = WebUtility.HtmlEncode(FormatCompactReference(reference));
        var linkText = emitUrlTag
            ? selfClosingUrlTag
                ? $"<url {compactReference}/>"
                : $"<url>{compactReference}</url>"
            : original;
        if (allowInline && CanInline(reference, parsed.Content, currentHref))
        {
            state.InlineCount++;
            var previousInlineThumbnailCount = state.InlineThumbnailCount;
            var inlineBody = await ProcessBodyAsync(
                parsed.Content,
                reference.Href,
                allowInline: false,
                insideInline: true,
                cancellationToken);

            state.InlineThumbnailCount = previousInlineThumbnailCount;
            return $"{linkText}<inline>{NormalizeGeneratedBody(inlineBody)}</inline>";
        }

        if (!string.IsNullOrWhiteSpace(parsed.Metadata.Thumbnail) && CanShowThumbnail(insideInline))
        {
            return $"{linkText}<thumbnail>{TrimPreview(parsed.Metadata.Thumbnail)}</thumbnail>";
        }

        return linkText;
    }

    private bool CanInline(AurlReference reference, string content, string currentHref)
    {
        if (reference.Href == currentHref)
        {
            return false;
        }

        if (!state.VisitedInlineHrefs.Add(reference.Href))
        {
            return false;
        }

        return state.InlineCount < options.MaxInline &&
            content.Length <= options.InlineMaxChars &&
            CountWords(content) <= options.InlineMaxWords;
    }

    private bool CanShowThumbnail(bool insideInline)
    {
        if (insideInline)
        {
            if (state.InlineThumbnailCount >= options.MaxInlineThumbnails)
            {
                return false;
            }

            state.InlineThumbnailCount++;
            return true;
        }

        if (state.ThumbnailCount >= options.MaxThumbnails)
        {
            return false;
        }

        state.ThumbnailCount++;
        return true;
    }

    private string TrimPreview(string value)
    {
        var normalized = NormalizeGeneratedBody(value);
        if (normalized.Length <= options.ThumbnailMaxChars && CountWords(normalized) <= options.ThumbnailMaxWords)
        {
            return WebUtility.HtmlEncode(normalized);
        }

        var words = WordRegex().Matches(normalized)
            .Select(match => match.Value)
            .Take(options.ThumbnailMaxWords)
            .ToArray();
        var byWords = string.Join(' ', words);
        var limited = byWords.Length == 0 ? normalized : byWords;

        if (limited.Length > options.ThumbnailMaxChars)
        {
            limited = limited[..options.ThumbnailMaxChars].TrimEnd();
        }

        return WebUtility.HtmlEncode(limited);
    }

    private static string NormalizeGeneratedBody(string value)
    {
        return WhitespaceRegex().Replace(value.Trim(), " ");
    }

    private AurlReference ResolveLinkReference(string referenceText, string currentHref, bool allowRelative)
    {
        if (!allowRelative || !referenceText.StartsWith('/'))
        {
            return engine.Parse(referenceText);
        }

        var current = engine.Parse(currentHref);
        var split = SplitLinkReference(referenceText);
        var path = ResolveRelativePath(current.Path, split.Head);
        var compact = FormatCompactReference(current.Auth, path, split.QueryString, split.Fragment);
        return engine.Parse(compact);
    }

    private static LinkReferenceParts SplitLinkReference(string value)
    {
        var hashIndex = value.IndexOf('#');
        var beforeHash = hashIndex == -1 ? value : value[..hashIndex];
        var fragment = hashIndex == -1 ? string.Empty : value[(hashIndex + 1)..];
        var queryIndex = beforeHash.IndexOf('?');
        var head = queryIndex == -1 ? beforeHash : beforeHash[..queryIndex];
        var query = queryIndex == -1 ? string.Empty : beforeHash[(queryIndex + 1)..];
        return new LinkReferenceParts(head, query, fragment);
    }

    private static string ResolveRelativePath(string currentPath, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            throw new AurlException("invalid-path", "relative link path cannot be empty");
        }

        var parts = new List<string>();
        relativePath = relativePath.TrimStart('/');
        if (relativePath.Length == 0)
        {
            throw new AurlException("invalid-path", "relative link path cannot be empty");
        }

        var currentParts = currentPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (currentParts.Length > 1)
        {
            parts.AddRange(currentParts[..^1]);
        }

        foreach (var segment in relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (parts.Count == 0)
                {
                    throw new AurlException("invalid-path", "relative link escapes root");
                }

                parts.RemoveAt(parts.Count - 1);
                continue;
            }

            parts.Add(segment);
        }

        return string.Join('/', parts);
    }

    private static string FormatCompactReference(AurlReference reference)
    {
        return FormatCompactReference(reference.Auth, reference.Path, reference.QueryString, reference.Fragment);
    }

    private static string FormatCompactReference(string? auth, string path, string queryString, string fragment)
    {
        var builder = new StringBuilder();
        if (auth is null)
        {
            builder.Append(':');
            builder.Append(path);
        }
        else
        {
            builder.Append(auth);
            if (path.Length > 0)
            {
                builder.Append('/');
                builder.Append(path);
            }
        }

        if (queryString.Length > 0)
        {
            builder.Append('?');
            builder.Append(queryString);
        }

        if (fragment.Length > 0)
        {
            builder.Append('#');
            builder.Append(fragment);
        }

        return builder.ToString();
    }

    private static int CountWords(string value)
    {
        return WordRegex().Matches(value).Count;
    }

    private static string TrimTrailingPunctuation(string value)
    {
        var end = value.Length;
        while (end > 0 && value[end - 1] is '.' or ',' or ';' or ')' or ']' or '}')
        {
            end--;
        }

        return value[..end];
    }

    private sealed class ProcessingState
    {
        public int InlineCount { get; set; }

        public int InlineThumbnailCount { get; set; }

        public int ThumbnailCount { get; set; }

        public int LinkInspectionCount { get; set; }

        public HashSet<string> VisitedInlineHrefs { get; } = new(StringComparer.Ordinal);
    }

    [GeneratedRegex("<url\\b(?:(?:\\s+(?<selfref>[^<>]*?))\\s*/>|[^>]*>(?<ref>.*?)</url>)", RegexOptions.Singleline)]
    private static partial Regex AurlTagRegex();

    [GeneratedRegex("aurl://[^\\s<>'\"]+")]
    private static partial Regex ExplicitAurlUrlRegex();

    [GeneratedRegex("[\\p{L}\\p{N}_]+")]
    private static partial Regex WordRegex();

    [GeneratedRegex("\\s+")]
    private static partial Regex WhitespaceRegex();

    private sealed record LinkReferenceParts(string Head, string QueryString, string Fragment);
}
