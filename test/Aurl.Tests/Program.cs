using Aurl;

var tests = new (string Name, Func<Task> Run)[]
{
    ("parses local shorthand and full local URL as equivalent", ParsesLocalShorthandAndFullLocalUrlAsEquivalent),
    ("parses auth shorthand and full auth URL as equivalent", ParsesAuthShorthandAndFullAuthUrlAsEquivalent),
    ("rejects removed legacy scheme", RejectsRemovedLegacyScheme),
    ("rejects colon-prefixed path segments", RejectsColonPrefixedPathSegments),
    ("trailing slashes are normalized away", TrailingSlashesAreNormalizedAway),
    ("query and fragment do not affect mapping lookup", QueryAndFragmentDoNotAffectMappingLookup),
    ("exact mapping overrides directory child mapping", ExactMappingOverridesDirectoryChildMapping),
    ("only directory mappings consume suffixes", OnlyDirectoryMappingsConsumeSuffixes),
    ("file and directory writes set text content", FileAndDirectoryWritesSetTextContent),
    ("text mappings can be writable runtime values", TextMappingsCanBeWritableRuntimeValues),
    ("url mappings are read-only", UrlMappingsAreReadOnly),
    ("file and directory mappings must be local", FileAndDirectoryMappingsMustBeLocal),
    ("YAML config loads mappings", YamlConfigLoadsMappings),
    ("YAML config saves mappings", YamlConfigSavesMappings),
    ("content parser reads leading metadata block", ContentParserReadsLeadingMetadataBlock),
    ("content parser leaves content unchanged without metadata block", ContentParserLeavesContentUnchangedWithoutMetadataBlock),
    ("content parser rejects malformed metadata block", ContentParserRejectsMalformedMetadataBlock),
    ("engine reads parsed content", EngineReadsParsedContent),
    ("default read processes aurl links", DefaultReadProcessesAurls),
    ("raw read processes only metadata", RawReadProcessesOnlyMetadata),
    ("raw read with metadata returns provider text", RawReadWithMetadataReturnsProviderText),
    ("query parameters do not configure read options", QueryParametersDoNotConfigureReadOptions),
    ("invalid aurl links preserve surrounding tags", InvalidAurlsPreserveSurroundingTags),
    ("inline read embeds short linked content", InlineReadEmbedsShortLinkedContent),
    ("link tags use compact refs and resolve relative paths", LinkTagsUseCompactRefsAndResolveRelativePaths),
    ("self closing link tags process references", SelfClosingLinkTagsProcessReferences),
    ("generated inline and thumbnail output collapses line breaks", GeneratedInlineAndThumbnailOutputCollapsesLineBreaks),
    ("default read limits thumbnails per output", DefaultReadLimitsThumbnailsPerOutput),
    ("read limits link inspections per call", ReadLimitsLinkInspectionsPerCall),
    ("delete removes file and directory child content", DeleteRemovesFileAndDirectoryChildContent),
    ("delete clears writable text content", DeleteClearsWritableTextContent),
    ("delete rejects URL mappings and directory roots", DeleteRejectsUrlMappingsAndDirectoryRoots)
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
    AssertEqual(StripUnstable(AurlParser.Parse(":docs")), StripUnstable(AurlParser.Parse("aurl:///docs")));
    AssertNull(AurlParser.Parse(":docs").Auth);
    AssertEqual("docs", AurlParser.Parse(":docs").Path);
    return Task.CompletedTask;
}

static Task ParsesAuthShorthandAndFullAuthUrlAsEquivalent()
{
    AssertEqual(StripUnstable(AurlParser.Parse("auth/docs")), StripUnstable(AurlParser.Parse("aurl://auth/docs")));
    AssertEqual("auth", AurlParser.Parse("auth").Auth);
    AssertEqual(string.Empty, AurlParser.Parse("auth").Path);
    return Task.CompletedTask;
}

static Task RejectsRemovedLegacyScheme()
{
    AssertThrows<AurlException>(() => AurlParser.Parse("ai" + "doc:///docs"));
    return Task.CompletedTask;
}

static Task RejectsColonPrefixedPathSegments()
{
    AssertThrows<AurlException>(() => AurlParser.Parse("::test"));
    AssertThrows<AurlException>(() => AurlParser.Parse("aurl:///%3Atest"));
    AssertThrows<AurlException>(() => AurlParser.Parse(":docs/:test"));
    return Task.CompletedTask;
}

static Task TrailingSlashesAreNormalizedAway()
{
    AssertEqual("docs", AurlParser.Parse(":docs/").Path);
    AssertEqual("docs", AurlParser.Parse("aurl://auth/docs/").Path);
    AssertEqual(string.Empty, AurlParser.Parse("aurl://auth/").Path);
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

static Task FileAndDirectoryMappingsMustBeLocal()
{
    AssertThrows<AurlException>(() => new AurlEngine([
        new AurlMapping { Auth = "team", Type = "file", Path = "docs/file1", Target = "file1.txt" }
    ]));

    AssertThrows<AurlException>(() => new AurlEngine([
        new AurlMapping { Auth = "team", Type = "dir", Path = "docs", Target = "." }
    ]));

    var textEngine = new AurlEngine([
        new AurlMapping { Auth = "team", Type = "text", Path = "docs/file1", Text = "remote logical text" }
    ]);

    AssertEqual("docs/file1", textEngine.Resolve("team/docs/file1").Mapping.Key);
    return Task.CompletedTask;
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

static async Task YamlConfigSavesMappings()
{
    var root = CreateTempDir();
    var configPath = Path.Combine(root, "aurl.config.yaml");
    await AurlConfig.SaveAsync(configPath, [
        new AurlMapping { Type = "file", Path = "docs/readme", Target = Path.Combine(root, "README.md"), Write = true }
    ]);

    var config = await AurlConfig.LoadAsync(configPath);
    var engine = new AurlEngine(config.Mappings);

    AssertEqual("docs/readme", engine.Resolve(":docs/readme").Mapping.Key);
}

static Task ContentParserReadsLeadingMetadataBlock()
{
    var parsed = AurlContentParser.Parse(
        "<aurl-metadata>\r\n" +
        "  <thumbnail>thumb.png</thumbnail>\r\n" +
        "</aurl-metadata>\r\n" +
        "# Title\r\n\r\n" +
        "Body text");

    AssertEqual(true, parsed.HasMetadata);
    AssertEqual("thumb.png", parsed.Metadata.Thumbnail);
    AssertEqual("# Title\r\n\r\nBody text", parsed.Content);
    return Task.CompletedTask;
}

static Task ContentParserLeavesContentUnchangedWithoutMetadataBlock()
{
    var content = "Intro\r\n<aurl-metadata><thumbnail>late.png</thumbnail></aurl-metadata>";
    var parsed = AurlContentParser.Parse(content);

    AssertEqual(false, parsed.HasMetadata);
    AssertNull(parsed.Metadata.Thumbnail);
    AssertEqual(content, parsed.Content);
    return Task.CompletedTask;
}

static Task ContentParserRejectsMalformedMetadataBlock()
{
    AssertThrows<AurlException>(() => AurlContentParser.Parse("<aurl-metadata><thumbnail>x</aurl-metadata>\nBody"));
    return Task.CompletedTask;
}

static async Task EngineReadsParsedContent()
{
    var engine = new AurlEngine([
        new AurlMapping
        {
            Type = "text",
            Path = "doc",
            Text = "<aurl-metadata><thumbnail>cover.jpg</thumbnail></aurl-metadata>\nBody"
        }
    ]);

    var parsed = await engine.ReadContentAsync(":doc");

    AssertEqual("cover.jpg", parsed.Metadata.Thumbnail);
    AssertEqual("Body", parsed.Content);
}

static async Task DefaultReadProcessesAurls()
{
    var engine = new AurlEngine([
        new AurlMapping
        {
            Type = "text",
            Path = "main",
            Text = "<aurl-metadata><thumbnail>main.png</thumbnail></aurl-metadata>\nSee aurl:///child"
        },
        new AurlMapping
        {
            Type = "text",
            Path = "child",
            Text = "<aurl-metadata><thumbnail>one two three</thumbnail></aurl-metadata>\nChild body"
        }
    ]);

    var read = await engine.ReadAsync(":main");

    AssertEqual("See aurl:///child<thumbnail>one two three</thumbnail>", read);
}

static async Task RawReadProcessesOnlyMetadata()
{
    var providerText = "<aurl-metadata><thumbnail>main.png</thumbnail></aurl-metadata>\n" +
        "See aurl:///child<inline>old</inline>";
    var engine = new AurlEngine([
        new AurlMapping { Type = "text", Path = "main", Text = providerText }
    ]);

    var read = await engine.ReadAsync(":main", new AurlReadOptions { Raw = true });

    AssertEqual("See aurl:///child<inline>old</inline>", read);
}

static async Task RawReadWithMetadataReturnsProviderText()
{
    var providerText = "<aurl-metadata><thumbnail>main.png</thumbnail></aurl-metadata>\nBody";
    var engine = new AurlEngine([
        new AurlMapping { Type = "text", Path = "main", Text = providerText }
    ]);

    var read = await engine.ReadAsync(":main", new AurlReadOptions { Raw = true, IncludeMetadata = true });

    AssertEqual(providerText, read);
}

static async Task QueryParametersDoNotConfigureReadOptions()
{
    var providerText = "<aurl-metadata><thumbnail>main.png</thumbnail></aurl-metadata>\nBody";
    var engine = new AurlEngine([
        new AurlMapping { Type = "text", Path = "main", Text = providerText }
    ]);

    var read = await engine.ReadAsync(":main?raw=true&metadata=true");

    AssertEqual("Body", read);
}

static async Task InvalidAurlsPreserveSurroundingTags()
{
    var engine = new AurlEngine([
        new AurlMapping
        {
            Type = "text",
            Path = "main",
            Text = "A <url>aurl:///missing</url><thumbnail>old</thumbnail> B"
        }
    ]);

    var read = await engine.ReadAsync(":main");

    AssertEqual("A <url>aurl:///missing</url><thumbnail>old</thumbnail> B", read);
}

static async Task InlineReadEmbedsShortLinkedContent()
{
    var engine = new AurlEngine([
        new AurlMapping { Type = "text", Path = "main", Text = "See <url>aurl:///child</url>" },
        new AurlMapping { Type = "text", Path = "child", Text = "Small child" }
    ]);

    var read = await engine.ReadAsync(":main", new AurlReadOptions { Inline = true });

    AssertEqual("See <url>:child</url><inline>Small child</inline>", read);
}

static async Task LinkTagsUseCompactRefsAndResolveRelativePaths()
{
    var localEngine = new AurlEngine([
        new AurlMapping { Type = "text", Path = "docs/main", Text = "See <url>/child</url> and <url>/../shared</url>" },
        new AurlMapping { Type = "text", Path = "docs/child", Text = "<aurl-metadata><thumbnail>child thumb</thumbnail></aurl-metadata>\nChild" },
        new AurlMapping { Type = "text", Path = "shared", Text = "<aurl-metadata><thumbnail>shared thumb</thumbnail></aurl-metadata>\nShared" }
    ]);

    var localRead = await localEngine.ReadAsync(":docs/main");

    AssertEqual("See <url>:docs/child</url><thumbnail>child thumb</thumbnail> and <url>:shared</url><thumbnail>shared thumb</thumbnail>", localRead);

    var authEngine = new AurlEngine([
        new AurlMapping { Auth = "team", Type = "text", Path = "docs/main", Text = "See <url>/child</url>" },
        new AurlMapping { Auth = "team", Type = "text", Path = "docs/child", Text = "<aurl-metadata><thumbnail>team thumb</thumbnail></aurl-metadata>\nChild" }
    ]);

    var authRead = await authEngine.ReadAsync("team/docs/main");

    AssertEqual("See <url>team/docs/child</url><thumbnail>team thumb</thumbnail>", authRead);

    var normalEngine = new AurlEngine([
        new AurlMapping { Type = "text", Path = "main", Text = "See <url>child</url>" },
        new AurlMapping { Auth = "child", Type = "text", Path = string.Empty, Text = "<aurl-metadata><thumbnail>auth thumb</thumbnail></aurl-metadata>\nChild auth" }
    ]);

    var normalRead = await normalEngine.ReadAsync(":main");

    AssertEqual("See <url>child</url><thumbnail>auth thumb</thumbnail>", normalRead);
}

static async Task SelfClosingLinkTagsProcessReferences()
{
    var engine = new AurlEngine([
        new AurlMapping
        {
            Type = "text",
            Path = "docs/main",
            Text = "A <url /child/> B <url :shared/> C <url />"
        },
        new AurlMapping { Type = "text", Path = "docs/child", Text = "<aurl-metadata><thumbnail>child</thumbnail></aurl-metadata>\nChild" },
        new AurlMapping { Type = "text", Path = "shared", Text = "<aurl-metadata><thumbnail>shared</thumbnail></aurl-metadata>\nShared" }
    ]);

    var read = await engine.ReadAsync(":docs/main");

    AssertEqual("A <url :docs/child/><thumbnail>child</thumbnail> B <url :shared/><thumbnail>shared</thumbnail> C <url />", read);
}

static async Task GeneratedInlineAndThumbnailOutputCollapsesLineBreaks()
{
    var engine = new AurlEngine([
        new AurlMapping { Type = "text", Path = "main", Text = "See <url>aurl:///child</url>" },
        new AurlMapping
        {
            Type = "text",
            Path = "child",
            Text = "Line one\r\nLine two\r\n<url>aurl:///thumb</url>"
        },
        new AurlMapping
        {
            Type = "text",
            Path = "thumb",
            Text = "<aurl-metadata><thumbnail>thumb\r\ntext</thumbnail></aurl-metadata>\nBody"
        }
    ]);

    var read = await engine.ReadAsync(":main", new AurlReadOptions { Inline = true });

    AssertEqual("See <url>:child</url><inline>Line one Line two <url>:thumb</url></inline>", read);
}

static async Task DefaultReadLimitsThumbnailsPerOutput()
{
    var mappings = new List<AurlMapping>
    {
        new()
        {
            Type = "text",
            Path = "main",
            Text = string.Join(' ', Enumerable.Range(1, 21).Select(index => $"aurl:///child{index}"))
        }
    };

    mappings.AddRange(Enumerable.Range(1, 21).Select(index => new AurlMapping
    {
        Type = "text",
        Path = $"child{index}",
        Text = $"<aurl-metadata><thumbnail>thumb {index}</thumbnail></aurl-metadata>\nBody {index}"
    }));

    var engine = new AurlEngine(mappings);
    var read = await engine.ReadAsync(":main");

    AssertEqual(20, CountOccurrences(read, "<thumbnail>"));
    AssertEqual(true, read.Contains("aurl:///child21", StringComparison.Ordinal));
    AssertEqual(false, read.Contains("<thumbnail>thumb 21</thumbnail>", StringComparison.Ordinal));
}

static async Task ReadLimitsLinkInspectionsPerCall()
{
    var engine = new AurlEngine([
        new AurlMapping { Type = "text", Path = "main", Text = "aurl:///a aurl:///b aurl:///c" },
        new AurlMapping { Type = "text", Path = "a", Text = "<aurl-metadata><thumbnail>A</thumbnail></aurl-metadata>\nA body" },
        new AurlMapping { Type = "text", Path = "b", Text = "<aurl-metadata><thumbnail>B</thumbnail></aurl-metadata>\nB body" },
        new AurlMapping { Type = "text", Path = "c", Text = "<aurl-metadata><thumbnail>C</thumbnail></aurl-metadata>\nC body" }
    ]);

    var read = await engine.ReadAsync(":main", new AurlReadOptions { MaxLinkInspections = 2 });

    AssertEqual("aurl:///a<thumbnail>A</thumbnail> aurl:///b<thumbnail>B</thumbnail> aurl:///c", read);
}

static async Task DeleteRemovesFileAndDirectoryChildContent()
{
    var root = CreateTempDir();
    var exactFile = Path.Combine(root, "exact.txt");
    var childFile = Path.Combine(root, "child.txt");
    await File.WriteAllTextAsync(exactFile, "exact");
    await File.WriteAllTextAsync(childFile, "child");
    var engine = new AurlEngine([
        new AurlMapping { Type = "file", Path = "exact", Target = exactFile, Write = true },
        new AurlMapping { Type = "dir", Path = "docs", Target = root, Write = true }
    ]);

    var exactResult = await engine.DeleteAsync(":exact");
    var childResult = await engine.DeleteAsync(":docs/child.txt");

    AssertEqual(true, exactResult.Deleted);
    AssertEqual(true, childResult.Deleted);
    AssertEqual(false, File.Exists(exactFile));
    AssertEqual(false, File.Exists(childFile));
}

static async Task DeleteClearsWritableTextContent()
{
    var engine = new AurlEngine([
        new AurlMapping { Type = "text", Path = "state", Text = "value", Write = true }
    ]);

    var result = await engine.DeleteAsync(":state");

    AssertEqual(true, result.Deleted);
    AssertEqual(string.Empty, await engine.ReadAsync(":state"));
}

static async Task DeleteRejectsUrlMappingsAndDirectoryRoots()
{
    var root = CreateTempDir();
    var engine = new AurlEngine([
        new AurlMapping { Type = "url", Path = "remote", Url = "https://example.com" },
        new AurlMapping { Type = "dir", Path = "docs", Target = root, Write = true }
    ]);

    await AssertThrowsAsync<AurlException>(() => engine.DeleteAsync(":remote"));
    await AssertThrowsAsync<AurlException>(() => engine.DeleteAsync(":docs"));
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

static int CountOccurrences(string value, string pattern)
{
    var count = 0;
    var index = 0;
    while ((index = value.IndexOf(pattern, index, StringComparison.Ordinal)) != -1)
    {
        count++;
        index += pattern.Length;
    }

    return count;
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
