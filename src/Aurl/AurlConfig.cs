using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Aurl;

public sealed class AurlConfig
{
    private static readonly string[] ConfigNames = ["aurl.config.yaml", "aurl.config.yml"];

    public required string Path { get; init; }

    public required IReadOnlyList<AurlMapping> Mappings { get; init; }

    public static async Task<AurlConfig> LoadAsync(string? explicitPath = null, CancellationToken cancellationToken = default)
    {
        var configPath = !string.IsNullOrWhiteSpace(explicitPath)
            ? System.IO.Path.GetFullPath(explicitPath)
            : FindConfig(Directory.GetCurrentDirectory());

        if (configPath is null)
        {
            throw new AurlException("config-not-found", "no aurl config found");
        }

        var text = await File.ReadAllTextAsync(configPath, cancellationToken);
        var deserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .Build();

        try
        {
            var trimmed = text.TrimStart();
            var mappings = trimmed.StartsWith("-", StringComparison.Ordinal)
                ? deserializer.Deserialize<List<AurlMapping>>(text)
                : deserializer.Deserialize<YamlConfigDocument>(text)?.Mappings;

            return new AurlConfig
            {
                Path = configPath,
                Mappings = mappings ?? []
            };
        }
        catch (YamlException error)
        {
            throw new AurlException("invalid-config", $"invalid YAML config: {error.Message}");
        }
    }

    private static string? FindConfig(string start)
    {
        var current = System.IO.Path.GetFullPath(start);

        while (true)
        {
            foreach (var name in ConfigNames)
            {
                var candidate = System.IO.Path.Combine(current, name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            var parent = Directory.GetParent(current)?.FullName;
            if (parent is null || parent == current)
            {
                return null;
            }

            current = parent;
        }
    }

    private sealed class YamlConfigDocument
    {
        public List<AurlMapping>? Mappings { get; init; }
    }
}
