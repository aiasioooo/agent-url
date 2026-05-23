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
        var withoutGenerated = StripGeneratedTags(parsed.Content);
        return await ProcessBodyAsync(
            withoutGenerated,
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

        foreach (Match match in AidocLinkTagRegex().Matches(content))
        {
            builder.Append(await ProcessBareAidocLinksAsync(
                content[index..match.Index],
                currentHref,
                allowInline,
                insideInline,
                cancellationToken));

            var inner = match.Groups["ref"].Value.Trim();
            builder.Append(await TryExpandLinkAsync(
                match.Value,
                inner,
                currentHref,
                allowInline,
                insideInline,
                cancellationToken));
            index = match.Index + match.Length;
        }

        builder.Append(await ProcessBareAidocLinksAsync(
            content[index..],
            currentHref,
            allowInline,
            insideInline,
            cancellationToken));

        return builder.ToString();
    }

    private async Task<string> ProcessBareAidocLinksAsync(
        string content,
        string currentHref,
        bool allowInline,
        bool insideInline,
        CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        var index = 0;

        foreach (Match match in ExplicitAidocUrlRegex().Matches(content))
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
        CancellationToken cancellationToken)
    {
        AurlReference reference;
        try
        {
            reference = engine.Parse(referenceText);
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

        AidocContent parsed;
        try
        {
            parsed = AurlContentParser.Parse(raw);
        }
        catch (AurlException)
        {
            return original;
        }

        var linkTag = $"<aidoc-link>{WebUtility.HtmlEncode(reference.Href)}</aidoc-link>";
        if (allowInline && CanInline(reference, parsed.Content, currentHref))
        {
            state.InlineCount++;
            var previousInlineThumbnailCount = state.InlineThumbnailCount;
            var inlineBody = await ProcessBodyAsync(
                StripGeneratedTags(parsed.Content),
                reference.Href,
                allowInline: false,
                insideInline: true,
                cancellationToken);

            state.InlineThumbnailCount = previousInlineThumbnailCount;
            return $"{linkTag}<aidoc-inline>{inlineBody}</aidoc-inline>";
        }

        if (!string.IsNullOrWhiteSpace(parsed.Metadata.Thumbnail) && CanShowThumbnail(insideInline))
        {
            return $"{linkTag}<aidoc-thumbnail>{TrimPreview(parsed.Metadata.Thumbnail)}</aidoc-thumbnail>";
        }

        return linkTag;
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
        var normalized = WhitespaceRegex().Replace(value.Trim(), " ");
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

    public static string StripGeneratedTags(string content)
    {
        return GeneratedTagRegex().Replace(content, string.Empty);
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

        public HashSet<string> VisitedInlineHrefs { get; } = new(StringComparer.Ordinal);
    }

    [GeneratedRegex("<aidoc-link\\b[^>]*>(?<ref>.*?)</aidoc-link>", RegexOptions.Singleline)]
    private static partial Regex AidocLinkTagRegex();

    [GeneratedRegex("aidoc://[^\\s<>'\"]+")]
    private static partial Regex ExplicitAidocUrlRegex();

    [GeneratedRegex("<aidoc-(?:inline|thumbnail)\\b[^>]*>.*?</aidoc-(?:inline|thumbnail)>", RegexOptions.Singleline)]
    private static partial Regex GeneratedTagRegex();

    [GeneratedRegex("[\\p{L}\\p{N}_]+")]
    private static partial Regex WordRegex();

    [GeneratedRegex("\\s+")]
    private static partial Regex WhitespaceRegex();
}
