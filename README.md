# aurl

`aurl` is a logical document URL protocol.

`aurl` is a client/runtime for resolving those URLs through an explicit mapping table. An `aurl` path never means a filesystem path by itself. It only has meaning if the client has a matching mapping.

## References

An aurl reference may use the full protocol form or a shorthand form.

Local/no-auth references:

```text
:docs
aurl:///docs
```

These two forms are equivalent.

Authenticated references:

```text
auth/docs
aurl://auth/docs
```

These two forms are equivalent.

Auth with no path:

```text
auth
aurl://auth
```

These two forms are equivalent.

Trailing slashes are allowed and normalized away:

```text
aurl:///docs/
aurl://auth/docs/
aurl://auth/
```

## Parsing

Parsing produces:

- `auth`: string or null
- `path`: normalized logical path string
- `query`: parsed query parameters
- `fragment`: string
- `isLocal`: true when `auth` is null

Rules:

- `:<path>` means local/no-auth.
- `aurl:///<path>` means local/no-auth.
- `<auth>` means auth with no path.
- `<auth>/<path>` means auth with path.
- `aurl://<auth>` means auth with no path.
- `aurl://<auth>/<path>` means auth with path.
- Query parameters and fragments are not part of mapping lookup.
- Other URL schemes are invalid unless a specific client command supports them separately.

This means these are different:

```text
:docs/file1     local path docs/file1
docs/file1      auth docs, path file1
:docs           local path docs
docs            auth docs, no path
```

## Logical Path Normalization

Logical paths are normalized before lookup.

Recommended rules:

- Remove leading `/`.
- Remove trailing `/`.
- Use `/` as the only separator.
- Reject empty path segments.
- Reject `.` and `..` segments.
- Reject path segments that start with `:`.
- Decode percent-encoded path segments.

Examples:

```text
aurl:///docs/file1      -> path docs/file1
:docs/file1             -> path docs/file1
aurl://auth/docs/file1 -> auth auth, path docs/file1
```

## Mapping Model

A mapping connects an `(auth, path)` pair to a target.

Supported target kinds:

- directory
- file
- text
- URL

The mapping key is a logical path string. It is not a filesystem path.

Directory mappings may resolve child paths.

File, text, and URL mappings require exact path matches.

Any path-shaped string may be mapped directly. For example, `docs/file1/anything` can be an exact mapping even if `docs/file1` is also mapped.

## Resolution

Resolution must follow this order:

1. Parse the input reference.
2. Normalize the logical path.
3. Ignore query parameters and fragment for lookup.
4. Look for an exact mapping with the same auth and path.
5. If an exact mapping exists, use it.
6. Otherwise, find the longest directory mapping with the same auth whose path is a parent prefix.
7. If a directory mapping is found, resolve the remaining suffix under that directory target.
8. Otherwise, fail with not found.

Exact mappings always override directory child mappings.

Example:

```text
docs/dir1       maps to a directory
docs/dir1/file1 maps to text
```

Then:

```text
:docs/dir1/file1 -> exact text mapping
:docs/dir1/file2 -> directory mapping plus child file2
```

Only directory mappings consume suffixes.

Example:

```text
docs/file1 maps to a file
```

Then:

```text
:docs/file1          -> file mapping
:docs/file1/anything -> not found, unless docs/file1/anything is mapped exactly
```

## Target Semantics

Directory target:

- Exact mapping may represent the directory itself.
- Must be local/no-auth.
- Child paths resolve inside the target directory.
- Reads and writes operate on resolved child files.
- Implementations should prevent child paths from escaping the mapped directory.

File target:

- Requires exact mapping.
- Must be local/no-auth.
- Read returns file text.
- Write replaces file text when writes are allowed.

Text target:

- Requires exact mapping.
- Read returns the mapped text.
- Write may update runtime text when writes are allowed.
- Implementations may choose whether text writes are persistent.

URL target:

- Requires exact mapping.
- Read performs HTTP GET for `http` or `https`.
- Write is not supported for now.

## Content Metadata

Content may start with an XML metadata block:

```xml
<aurl-metadata>
  <thumbnail>this is a summary</thumbnail>
</aurl-metadata>
Actual content starts here.
```

When the block exists at the start of content, metadata is parsed from the XML and actual content begins at the start of the next line after the closing `</aurl-metadata>` tag.

For now, supported metadata fields are:

- `thumbnail`: text value from the `<thumbnail>` element

If content does not start with `<aurl-metadata>`, no metadata is parsed and the whole input is treated as actual content.

The C# library exposes this through `AurlContentParser.Parse(content)` and `AurlEngine.ReadContentAsync(ref)`.

## Read Modes

Reads have three output modes:

- Default: process content before returning it.
- Raw: process only metadata before returning it.
- Raw with metadata: return exact provider text.

Default read mode parses and removes a leading metadata block, then expands aurl links.

Raw mode parses and removes only the leading metadata block. It does not expand links and does not remove generated inline or thumbnail blocks.

Raw with metadata mode returns the provider text exactly as read from the mapped target.

In the C# API:

```csharp
await engine.ReadAsync(":doc"); // default processed output
await engine.ReadAsync(":doc", new AurlReadOptions { Raw = true }); // metadata-stripped body
await engine.ReadAsync(":doc", new AurlReadOptions { Raw = true, IncludeMetadata = true }); // provider text
```

From the CLI, use read flags:

```text
aurl read :doc --raw
aurl read :doc --raw --metadata
aurl read :doc --inline --max-inline 2
```

Supported CLI read flags:

- `--raw`
- `--metadata`
- `--inline`
- `--no-inline`
- `--inline-max-chars`
- `--inline-max-words`
- `--max-inline`
- `--thumbnail-max-chars`
- `--thumbnail-max-words`
- `--max-thumbnails`
- `--max-inline-thumbnails`
- `--max-link-inspections`

Query parameters remain part of the parsed reference but do not configure read processing.

## Link Processing

During default processing, aurl links are expanded when either form appears in content:

```xml
<url>:docs/file1</url>
<url :docs/file1/>
```

```text
aurl:///docs/file1
```

Inside `<url>`, references may be compact aurl refs, full `aurl://` refs, or relative paths. Only references that start with `/` are relative. Relative paths resolve against the current document path and are emitted as compact full refs by default.

Examples for a current document at `:docs/main`:

```xml
<url>/child</url>       -> <url>:docs/child</url>
<url /child/>           -> <url :docs/child/>
<url>/../shared</url>   -> <url>:shared</url>
<url :root/doc/>        -> <url :root/doc/>
<url>child</url>        -> parsed normally as auth `child`, no path
```

Only explicit `aurl://` URLs are auto-detected outside `<url>`. Shorthand forms such as `:docs/file1` are valid references for the CLI/API and inside `<url>`, but are not auto-detected in free text.

When an explicit `<url>` can be parsed and read, the output contains a normalized URL tag followed by generated content:

```xml
<url>:docs/file1</url><thumbnail>preview</thumbnail>
```

When a bare `aurl://` URL is found in text, it stays as a bare URL and generated content is appended after it:

```text
aurl:///docs/file1<thumbnail>preview</thumbnail>
```

or, when inline mode is enabled and the linked content is short enough:

```xml
<url>:docs/file1</url><inline>linked body</inline>
```

Default thresholds:

- Inline is disabled by default.
- When inline is enabled, at most 5 links are inlined.
- A link is inlineable when its metadata-stripped body is at most 350 characters and 60 words.
- Thumbnails are trimmed to at most 20 words or 100 characters.
- Default output shows at most 20 thumbnails.
- Default processing inspects at most 50 links per read.
- Links inside inlined content are not inlined recursively.
- Link thumbnails inside inlined content are disabled by default. Set `--max-inline-thumbnails` above `0` to allow them.

If a link inside `<url>` is invalid, inaccessible, or unreadable, the original `<url>` tag is preserved.

Default processing preserves existing `<inline>` and `<thumbnail>` tags as normal content.

## Writes

Write support is target-specific.

Recommended rules:

- Directory child target: write text to the resolved child file.
- File target: write text to the mapped file.
- Text target: update the mapped text value if writable.
- URL target: reject writes.
- Unmapped target: reject writes.
- Read-only mapping: reject writes.

File writes should be atomic when possible:

1. Write to a temporary file in the same directory.
2. Rename the temporary file over the target.

Implementations may create parent directories for file writes. If this behavior matters, expose it as a client policy.

## Explain Operation

Clients should provide an explain operation for debugging.

Given a reference, explain should return:

- normalized full reference
- auth
- logical path
- matched mapping path
- target kind
- whether the match was exact
- whether reads are allowed
- whether writes are allowed
- resolved file path or URL when applicable

## Errors

Recommended error categories:

- invalid input
- invalid URL
- unsupported scheme
- invalid auth
- invalid path
- invalid config
- mapping not found
- not readable
- not writable
- HTTP error

## Security

Important invariants:

- An `aurl` path is never a filesystem path by itself.
- Local/no-auth mode still uses mappings.
- No mapping means no access.
- Directory targets must prevent path traversal outside the mapped root.
- URL mappings should be restricted to `http` and `https`.
- Writes must be explicitly enabled per mapping.
- Query parameters must not change which mapping key is selected unless a future mapping type explicitly supports that behavior.

## Current C# CLI

The C# implementation exposes:

```text
aurl parse <ref>
aurl explain <ref> [--local|--config <path>]
aurl list [--local|--config <path>]
aurl read <ref> [--raw] [--metadata] [--inline] [--local|--config <path>]
aurl write <ref> --text <text> [--local|--config <path>]
aurl write <ref> --stdin [--local|--config <path>]
aurl delete <ref> [--local|--config <path>]
aurl map file <local-ref> <target> [--write] [--local|--config <path>]
aurl map dir <local-ref> <target> [--write] [--local|--config <path>]
aurl unmap <ref> [--local|--config <path>]
aurl help [command]
```

Use `aurl --help`, `aurl <command> --help`, or `aurl help <command>` for command help.

By default, the CLI uses the machine-global config at `%ProgramData%\aurl\aurl.config.yaml`.

Config scope options:

- Default: use the machine-global config.
- `--local`: use `aurl.config.yaml` or `aurl.config.yml` in the current directory or a parent directory. For `map`, create `aurl.config.yaml` in the current directory if no local config exists.
- `--config <path>`: use a specific config file.
- `AURL_CONFIG`: use a specific config file when no CLI scope option is supplied.

Example YAML config:

```yaml
mappings:
  - type: dir
    path: docs
    target: ./docs
    read: true
    write: true
  - type: text
    path: status
    text: ready
```

Create or update local file and directory mappings from PowerShell:

```powershell
aurl map file :docs/readme C:\A\docs\README.md
aurl map dir :docs C:\A\docs --write
```

`map` prints a compact confirmation:

```text
mapped file :docs/readme -> C:\A\docs\README.md
updated dir :docs -> C:\A\docs writable
```

These commands write to the machine-global config by default. Add `--local` to write to the nearest local config, or create `aurl.config.yaml` in the current directory if neither exists.

File and directory mappings must use a canonical local reference such as `:docs/readme` or `aurl:///docs/readme`. The `:` prefix means local/no-auth and is not part of the stored path, so `:docs/readme` stores path `docs/readme`. Bare `docs/readme` is not local; it parses as auth `docs`, path `readme`, and is rejected for file/dir mappings.

List configured mappings:

```powershell
aurl list
```

`list` prints one mapping per line:

```text
:docs	dir rw	C:\A\docs
:docs/readme	file	C:\A\docs\README.md
```

Remove a mapping without deleting its target:

```powershell
aurl unmap :docs/readme
```

Delete resolved writable content without removing its mapping:

```powershell
aurl delete :docs/readme
```

Delete behavior:

- File mappings delete the mapped file.
- Directory-child references delete the resolved child file.
- Text mappings are cleared when writable.
- URL mappings are rejected.
- Exact directory roots are rejected; `delete` does not remove mapped directories.

Build Release after changes:

```powershell
dotnet build Aurl.slnx -c Release
```

Install or update the PowerShell-accessible `aurl` command:

```powershell
dotnet pack src\Aurl.Cli\Aurl.Cli.csproj -c Release -o artifacts\package
dotnet tool update --global Aurl.Cli --add-source artifacts\package
```
