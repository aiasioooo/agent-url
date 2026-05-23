# aidoc / aurl

`aidoc` is a logical document URL protocol.

`aurl` is a client/runtime for resolving those URLs through an explicit mapping table. An `aidoc` path never means a filesystem path by itself. It only has meaning if the client has a matching mapping.

## References

An aurl reference may use the full protocol form or a shorthand form.

Local/no-auth references:

```text
:docs
aidoc:///docs
```

These two forms are equivalent.

Authenticated references:

```text
auth/docs
aidoc://auth/docs
```

These two forms are equivalent.

Auth with no path:

```text
auth
aidoc://auth
```

These two forms are equivalent.

Trailing slashes are allowed and normalized away:

```text
aidoc:///docs/
aidoc://auth/docs/
aidoc://auth/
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
- `aidoc:///<path>` means local/no-auth.
- `<auth>` means auth with no path.
- `<auth>/<path>` means auth with path.
- `aidoc://<auth>` means auth with no path.
- `aidoc://<auth>/<path>` means auth with path.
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
- Decode percent-encoded path segments.

Examples:

```text
aidoc:///docs/file1      -> path docs/file1
:docs/file1             -> path docs/file1
aidoc://auth/docs/file1 -> auth auth, path docs/file1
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
<aidoc-metadata>
  <thumbnail>thumb.png</thumbnail>
</aidoc-metadata>
Actual content starts here.
```

When the block exists at the start of content, metadata is parsed from the XML and actual content begins at the start of the next line after the closing `</aidoc-metadata>` tag.

For now, supported metadata fields are:

- `thumbnail`: text value from the `<thumbnail>` element

If content does not start with `<aidoc-metadata>`, no metadata is parsed and the whole input is treated as actual content.

The C# library exposes this through `AurlContentParser.Parse(content)` and `AurlEngine.ReadContentAsync(ref)`.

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

- An `aidoc` path is never a filesystem path by itself.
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
aurl read <ref> [--local|--config <path>]
aurl write <ref> --text <text> [--local|--config <path>]
aurl write <ref> --stdin [--local|--config <path>]
aurl map file <path> <target> [--write] [--local|--config <path>]
aurl map dir <path> <target> [--write] [--local|--config <path>]
aurl help [command]
```

Use `aurl --help`, `aurl <command> --help`, or `aurl help <command>` for command help.

By default, the CLI uses the machine-global config at `%ProgramData%\aidoc-link\aurl.config.yaml`.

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
aurl map file docs/readme C:\A\docs\README.md
aurl map dir docs C:\A\docs --write
```

These commands write to the machine-global config by default. Add `--local` to write to the nearest local config, or create `aurl.config.yaml` in the current directory if neither exists. File and directory mappings are always local/no-auth, so use `:docs/readme` or `aidoc:///docs/readme` to access them.

Build Release after changes:

```powershell
dotnet build AidocLink.slnx -c Release
```

Install or update the PowerShell-accessible `aurl` command:

```powershell
dotnet pack src\Aurl.Cli\Aurl.Cli.csproj -c Release -o artifacts\package
dotnet tool update --global AidocLink.Aurl --add-source artifacts\package
```
