namespace Aurl;

public sealed class AurlEngine
{
    private static readonly HashSet<string> ReadableTypes = new(StringComparer.Ordinal)
    {
        "dir",
        "file",
        "text",
        "url"
    };

    private static readonly HashSet<string> WritableTypes = new(StringComparer.Ordinal)
    {
        "dir",
        "file",
        "text"
    };

    private static readonly HttpClient Http = new();

    private readonly List<NormalizedAurlMapping> mappings;

    public AurlEngine(IEnumerable<AurlMapping>? mappings = null)
    {
        this.mappings = NormalizeMappings(mappings ?? []);
    }

    public AurlReference Parse(string input) => AurlParser.Parse(input);

    public AurlResolution Resolve(string input) => Resolve(AurlParser.Parse(input));

    public AurlResolution Resolve(AurlReference reference)
    {
        var exact = mappings.FirstOrDefault(mapping =>
            AurlParser.SameAuth(mapping.Auth, reference.Auth) && mapping.Key == reference.Path);

        if (exact is not null)
        {
            return BuildResolution(reference, exact, string.Empty, exact: true);
        }

        var directory = mappings
            .Where(mapping =>
                mapping.Type == "dir" &&
                AurlParser.SameAuth(mapping.Auth, reference.Auth) &&
                IsDirParent(mapping.Key, reference.Path))
            .OrderByDescending(mapping => mapping.Key.Length)
            .FirstOrDefault();

        if (directory is null)
        {
            throw new AurlException("not-found", $"no aurl mapping found for {reference.Href}");
        }

        var suffix = directory.Key.Length == 0
            ? reference.Path
            : reference.Path[(directory.Key.Length + 1)..];
        return BuildResolution(reference, directory, suffix, exact: false);
    }

    public AurlExplainResult Explain(string input)
    {
        var resolution = Resolve(input);
        return new AurlExplainResult
        {
            Href = resolution.Reference.Href,
            Auth = resolution.Reference.Auth,
            Path = resolution.Reference.Path,
            Type = resolution.Mapping.Type,
            Mapping = resolution.Mapping.Key,
            Exact = resolution.Exact,
            Readable = resolution.Readable,
            Writable = resolution.Writable,
            FilePath = resolution.FilePath,
            Url = resolution.Url
        };
    }

    public async Task<string> ReadAsync(string input, CancellationToken cancellationToken = default)
    {
        return await ReadAsync(input, options: null, cancellationToken);
    }

    public async Task<string> ReadAsync(
        string input,
        AurlReadOptions? options,
        CancellationToken cancellationToken = default)
    {
        var reference = AurlParser.Parse(input);
        var effectiveOptions = BuildReadOptions(reference, options);
        var raw = await ReadRawAsync(reference, cancellationToken);

        if (effectiveOptions.Raw)
        {
            return effectiveOptions.IncludeMetadata
                ? raw
                : AurlContentParser.Parse(raw).Content;
        }

        var processor = new AurlContentProcessor(this, effectiveOptions);
        return await processor.ProcessAsync(raw, reference.Href, cancellationToken);
    }

    public async Task<AurlReadResult> ReadResultAsync(
        string input,
        AurlReadOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var reference = AurlParser.Parse(input);
        var effectiveOptions = BuildReadOptions(reference, options);
        var raw = await ReadRawAsync(reference, cancellationToken);
        var parsed = AurlContentParser.Parse(raw);

        if (effectiveOptions.Raw)
        {
            return new AurlReadResult
            {
                Href = reference.Href,
                Content = effectiveOptions.IncludeMetadata ? raw : parsed.Content,
                Raw = true,
                Processed = false,
                HasMetadata = parsed.HasMetadata,
                Metadata = parsed.Metadata
            };
        }

        var processor = new AurlContentProcessor(this, effectiveOptions);
        return new AurlReadResult
        {
            Href = reference.Href,
            Content = await processor.ProcessAsync(raw, reference.Href, cancellationToken),
            Raw = false,
            Processed = true,
            HasMetadata = parsed.HasMetadata,
            Metadata = parsed.Metadata
        };
    }

    public async Task<string> ReadRawAsync(string input, CancellationToken cancellationToken = default)
    {
        return await ReadRawAsync(AurlParser.Parse(input), cancellationToken);
    }

    internal async Task<string> ReadRawAsync(AurlReference reference, CancellationToken cancellationToken = default)
    {
        var resolution = Resolve(reference);
        EnsureReadable(resolution);

        if (resolution.Mapping.Type == "text")
        {
            return mappings.Single(mapping =>
                mapping.Type == "text" &&
                mapping.Key == resolution.Mapping.Key &&
                AurlParser.SameAuth(mapping.Auth, resolution.Mapping.Auth)).Text;
        }

        if (resolution.Mapping.Type == "url")
        {
            using var response = await Http.GetAsync(resolution.Url, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new AurlException("http-error", $"GET {resolution.Url} returned {(int)response.StatusCode}");
            }

            return await response.Content.ReadAsStringAsync(cancellationToken);
        }

        if (resolution.Mapping.Type is "file" or "dir")
        {
            if (resolution.FilePath is null)
            {
                throw new AurlException("not-readable", "directory mappings require a child path to read a file");
            }

            return await File.ReadAllTextAsync(resolution.FilePath, cancellationToken);
        }

        throw new AurlException("not-readable", $"unsupported mapping type: {resolution.Mapping.Type}");
    }

    public async Task<AidocContent> ReadContentAsync(string input, CancellationToken cancellationToken = default)
    {
        return AurlContentParser.Parse(await ReadRawAsync(input, cancellationToken));
    }

    public async Task<AurlWriteResult> WriteAsync(string input, string text, CancellationToken cancellationToken = default)
    {
        if (text is null)
        {
            throw new AurlException("invalid-input", "write content must be a string");
        }

        var resolution = Resolve(input);
        EnsureWritable(resolution);

        if (resolution.Mapping.Type == "text")
        {
            var mapping = mappings.Single(item =>
                item.Type == "text" &&
                item.Key == resolution.Mapping.Key &&
                AurlParser.SameAuth(item.Auth, resolution.Mapping.Auth));
            mapping.Text = text;
            return new AurlWriteResult { Type = "text", Path = mapping.Key };
        }

        if (resolution.Mapping.Type is "file" or "dir")
        {
            if (resolution.FilePath is null)
            {
                throw new AurlException("not-writable", "directory mappings require a child path to write a file");
            }

            await AtomicWriteFileAsync(resolution.FilePath, text, cancellationToken);
            return new AurlWriteResult { Type = "file", FilePath = resolution.FilePath };
        }

        throw new AurlException("not-writable", $"unsupported writable mapping type: {resolution.Mapping.Type}");
    }

    public Task<AurlDeleteResult> DeleteAsync(string input, CancellationToken cancellationToken = default)
    {
        var resolution = Resolve(input);
        EnsureWritable(resolution);

        if (resolution.Mapping.Type == "text")
        {
            var mapping = mappings.Single(item =>
                item.Type == "text" &&
                item.Key == resolution.Mapping.Key &&
                AurlParser.SameAuth(item.Auth, resolution.Mapping.Auth));
            var hadContent = mapping.Text.Length > 0;
            mapping.Text = string.Empty;
            return Task.FromResult(new AurlDeleteResult
            {
                Type = "text",
                Path = mapping.Key,
                Deleted = hadContent
            });
        }

        if (resolution.Mapping.Type is "file" or "dir")
        {
            if (resolution.FilePath is null)
            {
                throw new AurlException("not-writable", "directory mappings require a child path to delete a file");
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(resolution.FilePath))
            {
                throw new AurlException("not-found", $"file not found: {resolution.FilePath}");
            }

            File.Delete(resolution.FilePath);
            return Task.FromResult(new AurlDeleteResult
            {
                Type = "file",
                FilePath = resolution.FilePath,
                Deleted = true
            });
        }

        throw new AurlException("not-writable", $"unsupported deletable mapping type: {resolution.Mapping.Type}");
    }

    private static List<NormalizedAurlMapping> NormalizeMappings(IEnumerable<AurlMapping> mappings)
    {
        var normalized = new List<NormalizedAurlMapping>();
        var index = 0;

        foreach (var mapping in mappings)
        {
            if (mapping is null)
            {
                throw new AurlException("invalid-config", $"mapping {index} must be an object");
            }

            var type = mapping.Type ?? string.Empty;
            if (!ReadableTypes.Contains(type))
            {
                throw new AurlException("invalid-config", $"mapping {index} has unsupported type: {type}");
            }

            if (type is "dir" or "file" && mapping.Auth is not null)
            {
                throw new AurlException("invalid-config", $"{type} mapping {index} must be local and cannot set auth");
            }

            var key = AurlParser.NormalizeLogicalPath(mapping.Path ?? string.Empty);
            var item = new NormalizedAurlMapping
            {
                Type = type,
                Key = key,
                Auth = mapping.Auth,
                Read = mapping.Read != false,
                Write = mapping.Write == true
            };

            if (type == "dir")
            {
                if (string.IsNullOrWhiteSpace(mapping.Target))
                {
                    throw new AurlException("invalid-config", $"dir mapping {key} requires a target");
                }

                item.Root = Path.GetFullPath(mapping.Target);
            }
            else if (type == "file")
            {
                if (string.IsNullOrWhiteSpace(mapping.Target))
                {
                    throw new AurlException("invalid-config", $"file mapping {key} requires a target");
                }

                item.FilePath = Path.GetFullPath(mapping.Target);
            }
            else if (type == "text")
            {
                item.Text = mapping.Text ?? string.Empty;
            }
            else if (type == "url")
            {
                if (string.IsNullOrWhiteSpace(mapping.Url) ||
                    !Uri.TryCreate(mapping.Url, UriKind.Absolute, out var uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                {
                    throw new AurlException("invalid-config", $"url mapping {key} requires an http/https URL");
                }

                item.Url = mapping.Url;
                item.Write = false;
            }

            if (!WritableTypes.Contains(type))
            {
                item.Write = false;
            }

            normalized.Add(item);
            index++;
        }

        return normalized;
    }

    private static AurlReadOptions BuildReadOptions(AurlReference reference, AurlReadOptions? options)
    {
        var effective = options?.Clone() ?? new AurlReadOptions();
        effective.ApplyQuery(reference);
        return effective;
    }

    private static bool IsDirParent(string parent, string child)
    {
        if (parent.Length == 0)
        {
            return child.Length != 0;
        }

        return child.StartsWith($"{parent}/", StringComparison.Ordinal);
    }

    private static AurlResolution BuildResolution(
        AurlReference reference,
        NormalizedAurlMapping mapping,
        string suffix,
        bool exact)
    {
        string? filePath = null;
        string? url = null;

        if (mapping.Type == "dir" && suffix.Length > 0)
        {
            filePath = SafeJoin(mapping.Root ?? string.Empty, suffix);
        }
        else if (mapping.Type == "file")
        {
            filePath = mapping.FilePath;
        }
        else if (mapping.Type == "url")
        {
            url = mapping.Url;
        }

        return new AurlResolution(reference, mapping, suffix, exact, filePath, url);
    }

    private static string SafeJoin(string root, string suffix)
    {
        var resolvedRoot = Path.GetFullPath(root);
        var resolved = Path.GetFullPath(Path.Combine(resolvedRoot, suffix));
        var relative = Path.GetRelativePath(resolvedRoot, resolved);

        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
        {
            throw new AurlException("invalid-path", "resolved path escapes mapped directory");
        }

        return resolved;
    }

    private static async Task AtomicWriteFileAsync(string filePath, string text, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temp = Path.Combine(
            directory ?? Directory.GetCurrentDirectory(),
            $".{Path.GetFileName(filePath)}.{Environment.ProcessId}.{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.tmp");

        await File.WriteAllTextAsync(temp, text, cancellationToken);
        File.Move(temp, filePath, overwrite: true);
    }

    private static void EnsureReadable(AurlResolution resolution)
    {
        if (!resolution.Readable)
        {
            throw new AurlException("not-readable", $"mapping {resolution.Mapping.Key} is not readable");
        }
    }

    private static void EnsureWritable(AurlResolution resolution)
    {
        if (!resolution.Writable)
        {
            throw new AurlException("not-writable", $"mapping {resolution.Mapping.Key} is not writable");
        }
    }
}
