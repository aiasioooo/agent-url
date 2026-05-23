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

    var config = await AurlConfig.LoadAsync(Environment.GetEnvironmentVariable("AURL_CONFIG"));
    var engine = new AurlEngine(config.Mappings);

    if (command == "explain")
    {
        PrintJson(engine.Explain(RequireRef(rest)));
    }
    else if (command == "read")
    {
        Console.Write(await engine.ReadAsync(RequireRef(rest)));
    }
    else if (command == "write")
    {
        var reference = RequireRef(rest);
        var text = await ReadWriteTextAsync(rest.Skip(1).ToArray());
        PrintJson(await engine.WriteAsync(reference, text));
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
      read      Read resolved content.
      write     Write text to a resolved target.
      help      Show help.

    Options:
      -h, --help  Show help.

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
          aurl explain <ref>

        Resolve a reference against YAML mappings and print resolution details as JSON.
        """);
    }
    else if (command == "read")
    {
        Console.WriteLine("""
        Usage:
          aurl read <ref>

        Read resolved content from a file, directory child, text mapping, or URL mapping.
        """);
    }
    else if (command == "write")
    {
        Console.WriteLine("""
        Usage:
          aurl write <ref> --text <text>
          aurl write <ref> --stdin

        Write text to a writable file, directory child, or text mapping.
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
