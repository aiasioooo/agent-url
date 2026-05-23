using Aurl;

var tests = new (string Name, Func<Task> Run)[]
{
    ("parses local shorthand and full local URL as equivalent", ParsesLocalShorthandAndFullLocalUrlAsEquivalent),
    ("parses auth shorthand and full auth URL as equivalent", ParsesAuthShorthandAndFullAuthUrlAsEquivalent),
    ("trailing slashes are normalized away", TrailingSlashesAreNormalizedAway),
    ("query and fragment do not affect mapping lookup", QueryAndFragmentDoNotAffectMappingLookup),
    ("exact mapping overrides directory child mapping", ExactMappingOverridesDirectoryChildMapping),
    ("only directory mappings consume suffixes", OnlyDirectoryMappingsConsumeSuffixes),
    ("file and directory writes set text content", FileAndDirectoryWritesSetTextContent),
    ("text mappings can be writable runtime values", TextMappingsCanBeWritableRuntimeValues),
    ("url mappings are read-only", UrlMappingsAreReadOnly),
    ("YAML config loads mappings", YamlConfigLoadsMappings)
};

var failed = 0;
foreach (var test in tests)
{
    try
    {
        await test.Run();
        Console.WriteLine($"PASS {test.Name}");
    }
    catch (Exception error)
    {
        failed++;
        Console.Error.WriteLine($"FAIL {test.Name}");
        Console.Error.WriteLine(error);
    }
}

if (failed > 0)
{
    Environment.ExitCode = 1;
}

static Task ParsesLocalShorthandAndFullLocalUrlAsEquivalent()
{
    AssertEqual(StripUnstable(AurlParser.Parse(":docs")), StripUnstable(AurlParser.Parse("aidoc:///docs")));
    AssertNull(AurlParser.Parse(":docs").Auth);
    AssertEqual("docs", AurlParser.Parse(":docs").Path);
    return Task.CompletedTask;
}

static Task ParsesAuthShorthandAndFullAuthUrlAsEquivalent()
{
    AssertEqual(StripUnstable(AurlParser.Parse("auth/docs")), StripUnstable(AurlParser.Parse("aidoc://auth/docs")));
    AssertEqual("auth", AurlParser.Parse("auth").Auth);
    AssertEqual(string.Empty, AurlParser.Parse("auth").Path);
    return Task.CompletedTask;
}

static Task TrailingSlashesAreNormalizedAway()
{
    AssertEqual("docs", AurlParser.Parse(":docs/").Path);
    AssertEqual("docs", AurlParser.Parse("aidoc://auth/docs/").Path);
    AssertEqual(string.Empty, AurlParser.Parse("aidoc://auth/").Path);
    return Task.CompletedTask;
}

static Task QueryAndFragmentDoNotAffectMappingLookup()
{
    var engine = new AurlEngine([
        new AurlMapping { Type = "text", Path = "docs/file1", Text = "hello" }
    ]);

    AssertEqual("docs/file1", engine.Resolve(":docs/file1?x=1#part").Mapping.Key);
    return Task.CompletedTask;
}

static async Task ExactMappingOverridesDirectoryChildMapping()
{
    var root = CreateTempDir();
    await File.WriteAllTextAsync(Path.Combine(root, "file1"), "from dir");
    var engine = new AurlEngine([
        new AurlMapping { Type = "dir", Path = "docs/dir1", Target = root, Read = true, Write = true },
        new AurlMapping { Type = "text", Path = "docs/dir1/file1", Text = "exact" }
    ]);

    AssertEqual("exact", await engine.ReadAsync(":docs/dir1/file1"));
    await AssertThrowsAsync<FileNotFoundException>(() => engine.ReadAsync(":docs/dir1/other"));
}

static Task OnlyDirectoryMappingsConsumeSuffixes()
{
    var engine = new AurlEngine([
        new AurlMapping { Type = "file", Path = "docs/file1", Target = "file1.txt" }
    ]);

    AssertThrows<AurlException>(() => engine.Resolve(":docs/file1/anything"));
    return Task.CompletedTask;
}

static async Task FileAndDirectoryWritesSetTextContent()
{
    var root = CreateTempDir();
    var exactFile = Path.Combine(root, "exact.txt");
    var engine = new AurlEngine([
        new AurlMapping { Type = "dir", Path = "docs", Target = root, Write = true },
        new AurlMapping { Type = "file", Path = "single", Target = exactFile, Write = true }
    ]);

    await engine.WriteAsync(":docs/a.txt", "dir text");
    await engine.WriteAsync(":single", "file text");

    AssertEqual("dir text", await File.ReadAllTextAsync(Path.Combine(root, "a.txt")));
    AssertEqual("file text", await File.ReadAllTextAsync(exactFile));
}

static async Task TextMappingsCanBeWritableRuntimeValues()
{
    var engine = new AurlEngine([
        new AurlMapping { Type = "text", Path = "state", Text = "before", Write = true }
    ]);

    await engine.WriteAsync(":state", "after");

    AssertEqual("after", await engine.ReadAsync(":state"));
}

static async Task UrlMappingsAreReadOnly()
{
    var engine = new AurlEngine([
        new AurlMapping { Type = "url", Path = "remote", Url = "https://example.com", Write = true }
    ]);

    await AssertThrowsAsync<AurlException>(() => engine.WriteAsync(":remote", "nope"));
}

static async Task YamlConfigLoadsMappings()
{
    var root = CreateTempDir();
    var configPath = Path.Combine(root, "aurl.config.yaml");
    await File.WriteAllTextAsync(configPath, """
    mappings:
      - type: text
        path: docs/file1
        text: hello
    """);

    var config = await AurlConfig.LoadAsync(configPath);
    var engine = new AurlEngine(config.Mappings);

    AssertEqual("hello", await engine.ReadAsync(":docs/file1"));
}

static string StripUnstable(AurlReference reference) =>
    $"{reference.Auth}|{reference.Path}|{reference.QueryString}|{reference.Fragment}|{reference.IsLocal}|{reference.Href}";

static string CreateTempDir()
{
    var directory = Path.Combine(Path.GetTempPath(), $"aurl-{Guid.NewGuid():N}");
    Directory.CreateDirectory(directory);
    return directory;
}

static void AssertEqual<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new InvalidOperationException($"Expected {expected}, got {actual}");
    }
}

static void AssertNull(object? actual)
{
    if (actual is not null)
    {
        throw new InvalidOperationException($"Expected null, got {actual}");
    }
}

static void AssertThrows<TException>(Action action)
    where TException : Exception
{
    try
    {
        action();
    }
    catch (TException)
    {
        return;
    }

    throw new InvalidOperationException($"Expected {typeof(TException).Name}");
}

static async Task AssertThrowsAsync<TException>(Func<Task> action)
    where TException : Exception
{
    try
    {
        await action();
    }
    catch (TException)
    {
        return;
    }

    throw new InvalidOperationException($"Expected {typeof(TException).Name}");
}
