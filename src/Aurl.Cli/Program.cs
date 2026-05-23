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

    if (command is null or "help" or "--help" or "-h")
    {
        PrintHelp();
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
    aurl commands:
      aurl parse <ref>
      aurl explain <ref>
      aurl read <ref>
      aurl write <ref> --text <text>
      aurl write <ref> --stdin
    """);
}
