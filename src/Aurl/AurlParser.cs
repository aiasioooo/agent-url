using System.Text;
using System.Text.RegularExpressions;

namespace Aurl;

public static partial class AurlParser
{
    private const string AurlScheme = "aurl://";

    public static AurlReference Parse(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            throw new AurlException("invalid-input", "aurl input must be a non-empty string");
        }

        var raw = input.Trim();
        ParsedReference parsed;

        if (raw.StartsWith(AurlScheme, StringComparison.Ordinal))
        {
            parsed = ParseAurlUrl(raw);
        }
        else if (raw.StartsWith("://", StringComparison.Ordinal))
        {
            parsed = ParseAuthorityPath(raw[3..], forcedLocal: true);
        }
        else if (raw.StartsWith(":", StringComparison.Ordinal))
        {
            parsed = ParseLocalShorthand(raw[1..]);
        }
        else if (SchemeRegex().IsMatch(raw))
        {
            throw new AurlException("unsupported-scheme", $"unsupported URL scheme in {raw}");
        }
        else
        {
            parsed = ParseAuthorityPath(raw, forcedLocal: false);
        }

        var normalizedPath = NormalizeLogicalPath(parsed.Path);
        var auth = parsed.Auth;

        return new AurlReference
        {
            Auth = auth,
            Path = normalizedPath,
            Query = ParseQuery(parsed.QueryString),
            QueryString = parsed.QueryString,
            Fragment = parsed.Fragment,
            IsLocal = auth is null,
            Href = FormatAurlHref(auth, normalizedPath, parsed.QueryString, parsed.Fragment)
        };
    }

    public static string NormalizeLogicalPath(string? path)
    {
        var value = path ?? string.Empty;
        value = value.TrimStart('/');
        value = value.TrimEnd('/');

        if (value.Length == 0)
        {
            return string.Empty;
        }

        if (value.Contains('\\'))
        {
            throw new AurlException("invalid-path", "logical paths must use / separators");
        }

        var normalizedSegments = new List<string>();
        foreach (var segment in value.Split('/'))
        {
            if (segment.Length == 0)
            {
                throw new AurlException("invalid-path", "invalid logical path segment: (empty)");
            }

            var decoded = DecodePathSegment(segment);
            if (decoded is "." or "..")
            {
                throw new AurlException("invalid-path", $"invalid logical path segment: {decoded}");
            }

            if (decoded.StartsWith(':'))
            {
                throw new AurlException("invalid-path", $"invalid logical path segment: {decoded}");
            }

            normalizedSegments.Add(decoded);
        }

        return string.Join('/', normalizedSegments);
    }

    public static bool SameAuth(string? left, string? right) => left == right;

    private static ParsedReference ParseAurlUrl(string raw)
    {
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri))
        {
            throw new AurlException("invalid-url", $"invalid aurl URL: {raw}");
        }

        if (!string.Equals(uri.Scheme, "aurl", StringComparison.OrdinalIgnoreCase))
        {
            throw new AurlException("unsupported-scheme", $"unsupported URL scheme: {uri.Scheme}");
        }

        return new ParsedReference(
            string.IsNullOrEmpty(uri.Host) ? null : uri.Host,
            uri.AbsolutePath,
            uri.Query.Length == 0 ? string.Empty : uri.Query[1..],
            uri.Fragment.Length == 0 ? string.Empty : uri.Fragment[1..]);
    }

    private static ParsedReference ParseLocalShorthand(string rest)
    {
        var split = SplitQueryFragment(rest);
        return new ParsedReference(null, split.Head, split.QueryString, split.Fragment);
    }

    private static ParsedReference ParseAuthorityPath(string value, bool forcedLocal)
    {
        var split = SplitQueryFragment(value);
        if (forcedLocal)
        {
            return new ParsedReference(null, split.Head, split.QueryString, split.Fragment);
        }

        var slash = split.Head.IndexOf('/');
        var auth = slash == -1 ? split.Head : split.Head[..slash];
        var path = slash == -1 ? string.Empty : split.Head[(slash + 1)..];

        if (auth.Length == 0)
        {
            throw new AurlException("invalid-auth", "auth cannot be empty in auth shorthand");
        }

        return new ParsedReference(auth, path, split.QueryString, split.Fragment);
    }

    private static SplitReference SplitQueryFragment(string value)
    {
        var hashIndex = value.IndexOf('#');
        var beforeHash = hashIndex == -1 ? value : value[..hashIndex];
        var fragment = hashIndex == -1 ? string.Empty : value[(hashIndex + 1)..];
        var queryIndex = beforeHash.IndexOf('?');
        var head = queryIndex == -1 ? beforeHash : beforeHash[..queryIndex];
        var query = queryIndex == -1 ? string.Empty : beforeHash[(queryIndex + 1)..];

        return new SplitReference(head, query, fragment);
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> ParseQuery(string queryString)
    {
        var values = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (queryString.Length == 0)
        {
            return new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        }

        foreach (var pair in queryString.Split('&'))
        {
            var equals = pair.IndexOf('=');
            var rawName = equals == -1 ? pair : pair[..equals];
            var rawValue = equals == -1 ? string.Empty : pair[(equals + 1)..];
            var name = DecodeQueryComponent(rawName);
            var value = DecodeQueryComponent(rawValue);

            if (!values.TryGetValue(name, out var items))
            {
                items = [];
                values[name] = items;
            }

            items.Add(value);
        }

        return values.ToDictionary(
            item => item.Key,
            item => (IReadOnlyList<string>)item.Value,
            StringComparer.Ordinal);
    }

    private static string DecodePathSegment(string segment)
    {
        try
        {
            return Uri.UnescapeDataString(segment);
        }
        catch (UriFormatException)
        {
            throw new AurlException("invalid-path", $"invalid percent encoding in path segment: {segment}");
        }
    }

    private static string DecodeQueryComponent(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value.Replace("+", "%20", StringComparison.Ordinal));
        }
        catch (UriFormatException)
        {
            return value;
        }
    }

    private static string FormatAurlHref(string? auth, string path, string queryString, string fragment)
    {
        var encodedPath = string.Join('/', path
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.EscapeDataString));
        var builder = new StringBuilder();

        if (auth is null)
        {
            builder.Append("aurl:///");
            builder.Append(encodedPath);
        }
        else
        {
            builder.Append("aurl://");
            builder.Append(auth);
            if (encodedPath.Length > 0)
            {
                builder.Append('/');
                builder.Append(encodedPath);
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

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9+.-]*:")]
    private static partial Regex SchemeRegex();

    private sealed record ParsedReference(string? Auth, string Path, string QueryString, string Fragment);

    private sealed record SplitReference(string Head, string QueryString, string Fragment);
}
