using System.Text.Json;
using Aurl;

var exitCode = await RunAsync(args);
Environment.ExitCode = exitCode;

static async Task<int> RunAsync(string[] args)
{
    try
    {
        await MainAsync(args);
        return 0;
    }
    catch (AurlException error)
    {
        Console.Error.WriteLine($"{error.Code}: {error.Message}");
        return 1;
    }
}

static async Task MainAsync(string[] args)
{
    var command = args.Length > 0 ? args[0] : null;
    var rest = args.Skip(1).ToArray();

    if (command is null or "--help" or "-h")
    {
        PrintHelp();
        return;
    }

    if (command == "help")
    {
        if (rest.Length > 0)
        {
            PrintCommandHelp(rest[0]);
            return;
        }

        PrintHelp();
        return;
    }

    if (rest.Length > 0 && IsHelpOption(rest[0]))
    {
        PrintCommandHelp(command);
        return;
    }

    if (command == "parse")
    {
        PrintJson(AurlParser.Parse(RequireRef(rest)));
        return;
    }

    if (command == "map")
    {
        PrintJson(await MapAsync(rest));
        return;
    }

    if (command == "unmap")
    {
        var unmapArgs = ParseConfigOptions(rest);
        PrintJson(await UnmapAsync(unmapArgs));
        return;
    }

    var commandArgs = ParseConfigOptions(rest);
    var config = await LoadCliConfigAsync(commandArgs.Options);
    var engine = new AurlEngine(config.Mappings);

    if (command == "explain")
    {
        PrintJson(engine.Explain(RequireRef(commandArgs.Args)));
    }
    else if (command == "read")
    {
        var readArgs = ParseReadOptions(commandArgs.Args);
        Console.Write(await engine.ReadAsync(readArgs.Reference, readArgs.Options));
    }
    else if (command == "write")
    {
        var reference = RequireRef(commandArgs.Args);
        var text = await ReadWriteTextAsync(commandArgs.Args.Skip(1).ToArray());
        PrintJson(await engine.WriteAsync(reference, text));
    }
    else if (command == "delete")
    {
        PrintJson(await engine.DeleteAsync(RequireRef(commandArgs.Args)));
    }
    else
    {
        throw new AurlException("unknown-command", $"unknown command: {command}");
    }
}

static string RequireRef(string[] args)
{
    if (args.Length == 0 || string.IsNullOrEmpty(args[0]))
    {
        throw new AurlException("missing-argument", "missing aurl reference");
    }

    return args[0];
}

static async Task<string> ReadWriteTextAsync(string[] args)
{
    var textIndex = Array.IndexOf(args, "--text");
    if (textIndex != -1)
    {
        if (textIndex + 1 >= args.Length)
        {
            throw new AurlException("missing-argument", "--text requires a value");
        }

        return args[textIndex + 1];
    }

    if (args.Contains("--stdin", StringComparer.Ordinal) || args.Length == 0)
    {
        return await Console.In.ReadToEndAsync();
    }

    throw new AurlException("unknown-option", $"unknown write option: {args[0]}");
}

static ReadCommandArgs ParseReadOptions(string[] args)
{
    var remaining = new List<string>();
    var options = new AurlReadOptions();

    for (var index = 0; index < args.Length; index++)
    {
        var value = args[index];
        if (value == "--raw")
        {
            options.Raw = true;
        }
        else if (value == "--metadata")
        {
            options.IncludeMetadata = true;
        }
        else if (value == "--inline")
        {
            options.Inline = true;
        }
        else if (value == "--no-inline")
        {
            options.Inline = false;
        }
        else if (value is "--inline-max-chars" or "--inline-max-words" or "--max-inline" or "--max-thumbnails" or
                 "--thumbnail-max-chars" or "--thumbnail-max-words" or "--max-inline-thumbnails")
        {
            if (index + 1 >= args.Length || !int.TryParse(args[index + 1], out var number) || number < 0)
            {
                throw new AurlException("invalid-input", $"{value} requires a non-negative integer");
            }

            ApplyReadNumberOption(options, value, number);
            index++;
        }
        else if (value.StartsWith("-", StringComparison.Ordinal))
        {
            throw new AurlException("unknown-option", $"unknown read option: {value}");
        }
        else
        {
            remaining.Add(value);
        }
    }

    return new ReadCommandArgs(RequireRef(remaining.ToArray()), options);
}

static void ApplyReadNumberOption(AurlReadOptions options, string name, int value)
{
    if (name == "--inline-max-chars")
    {
        options.InlineMaxChars = value;
    }
    else if (name == "--inline-max-words")
    {
        options.InlineMaxWords = value;
    }
    else if (name == "--max-inline")
    {
        options.MaxInline = value;
    }
    else if (name == "--thumbnail-max-chars")
    {
        options.ThumbnailMaxChars = value;
    }
    else if (name == "--thumbnail-max-words")
    {
        options.ThumbnailMaxWords = value;
    }
    else if (name == "--max-thumbnails")
    {
        options.MaxThumbnails = value;
    }
    else if (name == "--max-inline-thumbnails")
    {
        options.MaxInlineThumbnails = value;
    }
}

static async Task<object> MapAsync(string[] args)
{
    if (args.Length < 3)
    {
        throw new AurlException("missing-argument", "usage: aurl map <file|dir> <path> <target> [--write] [--config <path>]");
    }

    var type = args[0];
    if (type is not ("file" or "dir"))
    {
        throw new AurlException("invalid-input", "map type must be file or dir");
    }

    var logicalPath = AurlParser.NormalizeLogicalPath(args[1]);
    var target = Path.GetFullPath(args[2]);
    var write = false;
    var configArgs = new List<string>();

    for (var index = 3; index < args.Length; index++)
    {
        if (args[index] == "--write")
        {
            write = true;
        }
        else if (args[index] is "--config" or "--local")
        {
            configArgs.Add(args[index]);
            if (args[index] == "--config")
            {
                if (index + 1 >= args.Length)
                {
                    throw new AurlException("missing-argument", "--config requires a value");
                }

                configArgs.Add(args[++index]);
            }
        }
        else
        {
            throw new AurlException("unknown-option", $"unknown map option: {args[index]}");
        }
    }

    var options = ParseConfigOptions(configArgs.ToArray()).Options;
    var config = await LoadCliConfigForWriteAsync(options);
    var mappings = config.Mappings.ToList();
    var existingIndex = mappings.FindIndex(mapping =>
        mapping.Auth is null &&
        string.Equals(AurlParser.NormalizeLogicalPath(mapping.Path ?? string.Empty), logicalPath, StringComparison.Ordinal));
    var next = new AurlMapping
    {
        Type = type,
        Path = logicalPath,
        Target = target,
        Write = write ? true : null
    };

    if (existingIndex == -1)
    {
        mappings.Add(next);
    }
    else
    {
        mappings[existingIndex] = next;
    }

    _ = new AurlEngine(mappings);
    await AurlConfig.SaveAsync(config.Path, mappings);

    return new
    {
        config = config.Path,
        scope = FormatScope(options.Scope),
        type,
        path = logicalPath,
        target,
        write,
        updated = existingIndex != -1
    };
}

static async Task<object> UnmapAsync(ParsedArgs args)
{
    var reference = AurlParser.Parse(RequireRef(args.Args));
    var config = await LoadCliConfigAsync(args.Options);
    var mappings = config.Mappings.ToList();
    var existingIndex = mappings.FindIndex(mapping =>
        string.Equals(mapping.Auth, reference.Auth, StringComparison.Ordinal) &&
        string.Equals(AurlParser.NormalizeLogicalPath(mapping.Path ?? string.Empty), reference.Path, StringComparison.Ordinal));

    if (existingIndex == -1)
    {
        throw new AurlException("not-found", $"no exact mapping found for {reference.Href}");
    }

    var removed = mappings[existingIndex];
    mappings.RemoveAt(existingIndex);
    await AurlConfig.SaveAsync(config.Path, mappings);

    return new
    {
        config = config.Path,
        scope = FormatScope(args.Options.Scope),
        href = reference.Href,
        type = removed.Type,
        path = reference.Path,
        auth = reference.Auth,
        removed = true
    };
}


static string FormatScope(ConfigScope scope) => scope switch
{
    ConfigScope.MachineGlobal => "machine-global",
    ConfigScope.Local => "local",
    ConfigScope.Explicit => "explicit",
    _ => scope.ToString()
};

static async Task<AurlConfig> LoadCliConfigAsync(ConfigOptions options)
{
    return options.Scope switch
    {
        ConfigScope.Explicit => await AurlConfig.LoadAsync(options.Path),
        ConfigScope.Local => await AurlConfig.LoadAsync(),
        _ when Environment.GetEnvironmentVariable("AURL_CONFIG") is { Length: > 0 } envPath =>
            await AurlConfig.LoadAsync(envPath),
        _ => await AurlConfig.LoadAsync(AurlConfig.MachineGlobalPath)
    };
}

static async Task<AurlConfig> LoadCliConfigForWriteAsync(ConfigOptions options)
{
    return options.Scope switch
    {
        ConfigScope.Explicit => await AurlConfig.LoadOrCreateAsync(options.Path),
        ConfigScope.Local => await AurlConfig.LoadOrCreateAsync(),
        _ when Environment.GetEnvironmentVariable("AURL_CONFIG") is { Length: > 0 } envPath =>
            await AurlConfig.LoadOrCreateAsync(envPath),
        _ => await AurlConfig.LoadOrCreateAsync(AurlConfig.MachineGlobalPath)
    };
}

static ParsedArgs ParseConfigOptions(string[] args)
{
    var remaining = new List<string>();
    var options = new ConfigOptions(ConfigScope.MachineGlobal, null);

    for (var index = 0; index < args.Length; index++)
    {
        if (args[index] == "--local")
        {
            if (options.Scope == ConfigScope.Explicit)
            {
                throw new AurlException("invalid-input", "--local cannot be used with --config");
            }

            options = new ConfigOptions(ConfigScope.Local, null);
        }
        else if (args[index] == "--config")
        {
            if (options.Scope == ConfigScope.Local)
            {
                throw new AurlException("invalid-input", "--config cannot be used with --local");
            }

            if (index + 1 >= args.Length)
            {
                throw new AurlException("missing-argument", "--config requires a value");
            }

            options = new ConfigOptions(ConfigScope.Explicit, args[++index]);
        }
        else
        {
            remaining.Add(args[index]);
        }
    }

    return new ParsedArgs(remaining.ToArray(), options);
}

static bool IsHelpOption(string value) => value is "--help" or "-h";

static void PrintJson(object value)
{
    var options = new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
    Console.WriteLine(JsonSerializer.Serialize(value, options));
}

static void PrintHelp()
{
    Console.WriteLine("""
    Usage:
      aurl <command> [options]

    Commands:
      parse     Parse an aidoc reference.
      explain   Explain how a reference resolves through mappings.
      read      Read resolved content, processed by default.
      write     Write text to a resolved target.
      delete    Delete resolved writable content.
      map       Add or update a local file or directory mapping.
      unmap     Remove an exact mapping from config.
      help      Show help.

    Options:
      --local          Use local config discovery instead of machine-global config.
      --config <path>  Use a specific config file.
      -h, --help       Show help.

    Run `aurl help <command>` for command-specific help.
    """);
}

static void PrintCommandHelp(string command)
{
    if (command == "parse")
    {
        Console.WriteLine("""
        Usage:
          aurl parse <ref>

        Parse an aidoc reference and print its normalized fields as JSON.
        """);
    }
    else if (command == "explain")
    {
        Console.WriteLine("""
        Usage:
          aurl explain <ref> [--local|--config <path>]

        Resolve a reference against YAML mappings and print resolution details as JSON.
        Uses the machine-global config by default.
        """);
    }
    else if (command == "read")
    {
        Console.WriteLine("""
        Usage:
          aurl read <ref> [--raw] [--metadata] [--inline] [read limits] [--local|--config <path>]

        Read resolved content from a file, directory child, text mapping, or URL mapping.
        Default output is processed: metadata is stripped and aidoc links are expanded.
        --raw strips/parses only metadata and returns the body without link expansion.
        --raw --metadata returns exact provider text.
        Uses the machine-global config by default.
        """);
    }
    else if (command == "write")
    {
        Console.WriteLine("""
        Usage:
          aurl write <ref> --text <text> [--local|--config <path>]
          aurl write <ref> --stdin [--local|--config <path>]

        Write text to a writable file, directory child, or text mapping.
        Uses the machine-global config by default.
        """);
    }
    else if (command == "delete")
    {
        Console.WriteLine("""
        Usage:
          aurl delete <ref> [--local|--config <path>]

        Delete resolved writable content. File and directory-child references delete the resolved file.
        Text mappings are cleared. URL mappings and exact directory roots are rejected.
        The mapping itself is not removed.
        Uses the machine-global config by default.
        """);
    }
    else if (command == "map")
    {
        Console.WriteLine("""
        Usage:
          aurl map file <path> <target> [--write] [--local|--config <path>]
          aurl map dir <path> <target> [--write] [--local|--config <path>]

        Add or update a local/no-auth file or directory mapping in YAML config.
        Uses the machine-global config by default. Use --local for current-directory config.
        """);
    }
    else if (command == "unmap")
    {
        Console.WriteLine("""
        Usage:
          aurl unmap <ref> [--local|--config <path>]

        Remove an exact mapping from YAML config without deleting its target content.
        Uses the machine-global config by default.
        """);
    }
    else if (command == "help" || IsHelpOption(command))
    {
        PrintHelp();
    }
    else
    {
        throw new AurlException("unknown-command", $"unknown command: {command}");
    }
}

internal enum ConfigScope
{
    MachineGlobal,
    Local,
    Explicit
}

internal sealed record ConfigOptions(ConfigScope Scope, string? Path);

internal sealed record ParsedArgs(string[] Args, ConfigOptions Options);

internal sealed record ReadCommandArgs(string Reference, AurlReadOptions Options);
