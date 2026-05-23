using System.Xml.Linq;

namespace Aurl;

public static class AurlContentParser
{
    private const string MetadataStart = "<aidoc-metadata";
    private const string MetadataEnd = "</aidoc-metadata>";

    public static AidocContent Parse(string content)
    {
        if (content is null)
        {
            throw new AurlException("invalid-input", "content must be a string");
        }

        if (!StartsWithMetadataBlock(content))
        {
            return new AidocContent
            {
                Metadata = new AidocMetadata(),
                Content = content,
                HasMetadata = false
            };
        }

        var endIndex = content.IndexOf(MetadataEnd, StringComparison.Ordinal);
        if (endIndex == -1)
        {
            throw new AurlException("invalid-input", "aidoc metadata block is missing its closing tag");
        }

        var blockEnd = endIndex + MetadataEnd.Length;
        var block = content[..blockEnd];
        var metadata = ParseMetadataBlock(block);
        var bodyStart = SkipSingleLineBreak(content, blockEnd);

        return new AidocContent
        {
            Metadata = metadata,
            Content = content[bodyStart..],
            HasMetadata = true
        };
    }

    private static bool StartsWithMetadataBlock(string content)
    {
        if (!content.StartsWith(MetadataStart, StringComparison.Ordinal))
        {
            return false;
        }

        if (content.Length == MetadataStart.Length)
        {
            return false;
        }

        var next = content[MetadataStart.Length];
        return next is '>' or ' ' or '\t' or '\r' or '\n';
    }

    private static AidocMetadata ParseMetadataBlock(string block)
    {
        try
        {
            var document = XDocument.Parse(block, LoadOptions.PreserveWhitespace);
            if (document.Root?.Name.LocalName != "aidoc-metadata")
            {
                throw new AurlException("invalid-input", "metadata root must be aidoc-metadata");
            }

            return new AidocMetadata
            {
                Thumbnail = document.Root.Element("thumbnail")?.Value
            };
        }
        catch (AurlException)
        {
            throw;
        }
        catch (Exception error) when (error is System.Xml.XmlException or InvalidOperationException)
        {
            throw new AurlException("invalid-input", $"invalid aidoc metadata XML: {error.Message}");
        }
    }

    private static int SkipSingleLineBreak(string content, int index)
    {
        if (index >= content.Length)
        {
            return index;
        }

        if (content[index] == '\r')
        {
            return index + (index + 1 < content.Length && content[index + 1] == '\n' ? 2 : 1);
        }

        if (content[index] == '\n')
        {
            return index + 1;
        }

        return index;
    }
}
