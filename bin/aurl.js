#!/usr/bin/env node
import path from "node:path";
import process from "node:process";
import { AurlError } from "../src/aurl-error.js";
import { loadConfig, loadOrCreateConfig, getMachineGlobalConfigPath, saveConfig } from "../src/config.js";
import { createAurlEngine } from "../src/engine.js";
import { formatCompactReference, normalizeLogicalPath, parseAurl } from "../src/parse.js";

const [, , command, ...args] = process.argv;

try {
  await main(command, args);
} catch (error) {
  if (error instanceof AurlError) {
    console.error(`${error.code}: ${error.message}`);
    process.exitCode = 1;
  } else {
    console.error(error?.stack ?? String(error));
    process.exitCode = 1;
  }
}

async function main(cmd, args) {
  if (!cmd || cmd === "--help" || cmd === "-h") {
    printHelp();
    return;
  }

  if (cmd === "help") {
    if (args[0]) {
      printCommandHelp(args[0]);
      return;
    }

    printHelp();
    return;
  }

  if (args[0] && isHelpOption(args[0])) {
    printCommandHelp(cmd);
    return;
  }

  if (cmd === "parse") {
    printJson(parseAurl(requireRef(args)));
    return;
  }

  if (cmd === "map") {
    printMapResult(await mapCommand(args));
    return;
  }

  if (cmd === "unmap") {
    const parsed = parseConfigOptions(args);
    printUnmapResult(await unmapCommand(parsed));
    return;
  }

  const parsed = parseConfigOptions(args);
  const config = await loadCliConfig(parsed.options);
  const engine = createAurlEngine(config.mappings);

  if (cmd === "explain") {
    printJson(engine.explain(requireRef(parsed.args)));
  } else if (cmd === "list") {
    printMappings(config.mappings);
  } else if (cmd === "read") {
    const readArgs = parseReadOptions(parsed.args);
    process.stdout.write(await engine.read(readArgs.reference, readArgs.options));
  } else if (cmd === "write") {
    const reference = requireRef(parsed.args);
    const text = await readWriteText(parsed.args.slice(1));
    printJson(await engine.write(reference, text));
  } else if (cmd === "delete") {
    printJson(await engine.delete(requireRef(parsed.args)));
  } else {
    throw new AurlError("unknown-command", `unknown command: ${cmd}`);
  }
}

function requireRef(args) {
  if (!args[0]) {
    throw new AurlError("missing-argument", "missing aurl reference");
  }
  return args[0];
}

async function readWriteText(args) {
  const textIndex = args.indexOf("--text");
  if (textIndex !== -1) {
    if (args[textIndex + 1] == null) {
      throw new AurlError("missing-argument", "--text requires a value");
    }
    return args[textIndex + 1];
  }

  if (args.includes("--stdin") || args.length === 0) {
    return readStdin();
  }

  throw new AurlError("unknown-option", `unknown write option: ${args[0]}`);
}

function parseReadOptions(args) {
  const remaining = [];
  const options = {};

  for (let index = 0; index < args.length; index += 1) {
    const value = args[index];
    if (value === "--raw") {
      options.raw = true;
    } else if (value === "--metadata") {
      options.includeMetadata = true;
    } else if (value === "--inline") {
      options.inline = true;
    } else if (value === "--no-inline") {
      options.inline = false;
    } else if ([
      "--inline-max-chars",
      "--inline-max-words",
      "--max-inline",
      "--thumbnail-max-chars",
      "--thumbnail-max-words",
      "--max-thumbnails",
      "--max-inline-thumbnails",
      "--max-link-inspections"
    ].includes(value)) {
      const number = Number.parseInt(args[index + 1] ?? "", 10);
      if (!Number.isInteger(number) || number < 0) {
        throw new AurlError("invalid-input", `${value} requires a non-negative integer`);
      }

      applyReadNumberOption(options, value, number);
      index += 1;
    } else if (value.startsWith("-")) {
      throw new AurlError("unknown-option", `unknown read option: ${value}`);
    } else {
      remaining.push(value);
    }
  }

  return {
    reference: requireRef(remaining),
    options
  };
}

function applyReadNumberOption(options, name, value) {
  if (name === "--inline-max-chars") {
    options.inlineMaxChars = value;
  } else if (name === "--inline-max-words") {
    options.inlineMaxWords = value;
  } else if (name === "--max-inline") {
    options.maxInline = value;
  } else if (name === "--thumbnail-max-chars") {
    options.thumbnailMaxChars = value;
  } else if (name === "--thumbnail-max-words") {
    options.thumbnailMaxWords = value;
  } else if (name === "--max-thumbnails") {
    options.maxThumbnails = value;
  } else if (name === "--max-inline-thumbnails") {
    options.maxInlineThumbnails = value;
  } else if (name === "--max-link-inspections") {
    options.maxLinkInspections = value;
  }
}

async function mapCommand(args) {
  if (args.length < 3) {
    throw new AurlError("missing-argument", "usage: aurl map <file|dir> <local-ref> <target> [--write] [--config <path>]");
  }

  const type = args[0];
  if (type !== "file" && type !== "dir") {
    throw new AurlError("invalid-input", "map type must be file or dir");
  }

  const reference = parseLocalMapReference(args[1]);
  const logicalPath = reference.path;
  const target = path.resolve(args[2]);
  let write = false;
  const configArgs = [];

  for (let index = 3; index < args.length; index += 1) {
    if (args[index] === "--write") {
      write = true;
    } else if (args[index] === "--config" || args[index] === "--local") {
      configArgs.push(args[index]);
      if (args[index] === "--config") {
        if (!args[index + 1]) {
          throw new AurlError("missing-argument", "--config requires a value");
        }

        configArgs.push(args[index + 1]);
        index += 1;
      }
    } else {
      throw new AurlError("unknown-option", `unknown map option: ${args[index]}`);
    }
  }

  const options = parseConfigOptions(configArgs).options;
  const config = await loadCliConfigForWrite(options);
  const mappings = [...config.mappings];
  const existingIndex = mappings.findIndex((mapping) => matchesReference(mapping, reference));
  const next = {
    type,
    path: logicalPath,
    target,
    write: write ? true : undefined
  };

  if (existingIndex === -1) {
    mappings.push(next);
  } else {
    mappings[existingIndex] = next;
  }

  createAurlEngine(mappings);
  await saveConfig(config.path, mappings);

  return {
    config: config.path,
    scope: formatScope(options.scope),
    type,
    path: logicalPath,
    target,
    write,
    updated: existingIndex !== -1
  };
}

async function unmapCommand(parsed) {
  const reference = parseAurl(requireRef(parsed.args));
  const config = await loadCliConfig(parsed.options);
  const mappings = [...config.mappings];
  const existingIndex = mappings.findIndex((mapping) => matchesReference(mapping, reference));

  if (existingIndex === -1) {
    throw new AurlError("not-found", `no exact mapping found for ${reference.href}`);
  }

  const removed = mappings[existingIndex];
  mappings.splice(existingIndex, 1);
  await saveConfig(config.path, mappings);

  return {
    config: config.path,
    scope: formatScope(parsed.options.scope),
    href: reference.href,
    type: removed.type ?? "",
    path: reference.path,
    auth: reference.auth
  };
}

function parseLocalMapReference(input) {
  const reference = parseAurl(input);
  if (!reference.isLocal) {
    throw new AurlError("invalid-input", "file and directory mappings must use a local reference such as :docs/readme or aurl:///docs/readme");
  }

  if (reference.path.length === 0) {
    throw new AurlError("invalid-input", "mapping path cannot be empty");
  }

  if (reference.queryString.length > 0 || reference.fragment.length > 0) {
    throw new AurlError("invalid-input", "mapping references cannot include query parameters or fragments");
  }

  return reference;
}

function matchesReference(mapping, reference) {
  if ((mapping.auth ?? null) === (reference.auth ?? null) &&
      normalizeLogicalPath(mapping.path ?? "") === reference.path) {
    return true;
  }

  return reference.isLocal && isLegacyLocalShorthandPath(mapping, reference.path);
}

function isLegacyLocalShorthandPath(mapping, pathValue) {
  if (mapping.auth != null || typeof mapping.path !== "string" || !mapping.path.startsWith(":")) {
    return false;
  }

  try {
    const parsed = parseAurl(mapping.path);
    return parsed.isLocal && parsed.path === pathValue;
  } catch {
    return false;
  }
}

async function loadCliConfig(options) {
  if (options.scope === "explicit") {
    return loadConfig(options.path);
  }

  if (options.scope === "local") {
    return loadConfig();
  }

  if (process.env.AURL_CONFIG) {
    return loadConfig(process.env.AURL_CONFIG);
  }

  return loadConfig(getMachineGlobalConfigPath());
}

async function loadCliConfigForWrite(options) {
  if (options.scope === "explicit") {
    return loadOrCreateConfig(options.path);
  }

  if (options.scope === "local") {
    return loadOrCreateConfig();
  }

  if (process.env.AURL_CONFIG) {
    return loadOrCreateConfig(process.env.AURL_CONFIG);
  }

  return loadOrCreateConfig(getMachineGlobalConfigPath());
}

function parseConfigOptions(args) {
  const remaining = [];
  const options = { scope: "machine-global", path: null };

  for (let index = 0; index < args.length; index += 1) {
    if (args[index] === "--local") {
      if (options.scope === "explicit") {
        throw new AurlError("invalid-input", "--local cannot be used with --config");
      }

      options.scope = "local";
      options.path = null;
    } else if (args[index] === "--config") {
      if (options.scope === "local") {
        throw new AurlError("invalid-input", "--config cannot be used with --local");
      }

      if (!args[index + 1]) {
        throw new AurlError("missing-argument", "--config requires a value");
      }

      options.scope = "explicit";
      options.path = args[index + 1];
      index += 1;
    } else {
      remaining.push(args[index]);
    }
  }

  return { args: remaining, options };
}

function formatScope(scope) {
  return scope;
}

function isHelpOption(value) {
  return value === "--help" || value === "-h";
}

function readStdin() {
  return new Promise((resolve, reject) => {
    let data = "";
    process.stdin.setEncoding("utf8");
    process.stdin.on("data", (chunk) => {
      data += chunk;
    });
    process.stdin.on("end", () => resolve(data));
    process.stdin.on("error", reject);
  });
}

function printJson(value) {
  console.log(JSON.stringify(value, null, 2));
}

function printMapResult(result) {
  const action = result.updated ? "updated" : "mapped";
  const writable = result.write ? " writable" : "";
  console.log(`${action} ${result.type} :${result.path} -> ${result.target}${writable}`);
}

function printUnmapResult(result) {
  console.log(`unmapped ${formatReference(result.auth, result.path)}`);
}

function printMappings(mappings) {
  if (mappings.length === 0) {
    console.log("(no mappings)");
    return;
  }

  const sorted = [...mappings].sort((left, right) => {
    const leftKey = `${left.auth ?? ""}\t${left.path ?? ""}`;
    const rightKey = `${right.auth ?? ""}\t${right.path ?? ""}`;
    return leftKey.localeCompare(rightKey);
  });

  for (const mapping of sorted) {
    const logicalPath = normalizeLogicalPath(mapping.path ?? "");
    const reference = formatReference(mapping.auth ?? null, logicalPath);
    const type = mapping.type ?? "";
    const writable = mapping.write === true ? " rw" : "";
    const target = formatMappingTarget(mapping);
    console.log(`${reference}\t${type}${writable}\t${target}`);
  }
}

function formatReference(auth, logicalPath) {
  if (auth == null) {
    return `:${logicalPath}`;
  }

  return logicalPath ? `${auth}/${logicalPath}` : auth;
}

function formatMappingTarget(mapping) {
  if (mapping.type === "file" || mapping.type === "dir") {
    return mapping.target ?? "";
  }

  if (mapping.type === "url") {
    return mapping.url ?? "";
  }

  if (mapping.type === "text") {
    return formatTextPreview(mapping.text ?? "");
  }

  return "";
}

function formatTextPreview(value) {
  const normalized = value.trim().split(/\s+/).filter(Boolean).join(" ");
  return normalized.length <= 60 ? normalized : `${normalized.slice(0, 60)}...`;
}

function printHelp() {
  console.log(`Usage:
  aurl <command> [options]

Commands:
  parse     Parse an aurl reference.
  explain   Explain how a reference resolves through mappings.
  list      List configured mappings.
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

Run "aurl help <command>" for command-specific help.`);
}

function printCommandHelp(commandName) {
  if (commandName === "parse") {
    console.log(`Usage:
  aurl parse <ref>

Parse an aurl reference and print its normalized fields as JSON.`);
  } else if (commandName === "explain") {
    console.log(`Usage:
  aurl explain <ref> [--local|--config <path>]

Resolve a reference against YAML mappings and print resolution details as JSON.
Uses the machine-global config by default.`);
  } else if (commandName === "list") {
    console.log(`Usage:
  aurl list [--local|--config <path>]

List mappings from YAML config.
Uses the machine-global config by default.`);
  } else if (commandName === "read") {
    console.log(`Usage:
  aurl read <ref> [--raw] [--metadata] [--inline] [read limits] [--local|--config <path>]

Read resolved content from a file, directory child, text mapping, or URL mapping.
Default output is processed: metadata is stripped and aurl links are expanded.
--raw strips/parses only metadata and returns the body without link expansion.
--raw --metadata returns exact provider text.
Uses the machine-global config by default.`);
  } else if (commandName === "write") {
    console.log(`Usage:
  aurl write <ref> --text <text> [--local|--config <path>]
  aurl write <ref> --stdin [--local|--config <path>]

Write text to a writable file, directory child, or text mapping.
Uses the machine-global config by default.`);
  } else if (commandName === "delete") {
    console.log(`Usage:
  aurl delete <ref> [--local|--config <path>]

Delete resolved writable content. File and directory-child references delete the resolved file.
Text mappings are cleared. URL mappings and exact directory roots are rejected.
The mapping itself is not removed.
Uses the machine-global config by default.`);
  } else if (commandName === "map") {
    console.log(`Usage:
  aurl map file <local-ref> <target> [--write] [--local|--config <path>]
  aurl map dir <local-ref> <target> [--write] [--local|--config <path>]

Add or update a local/no-auth file or directory mapping in YAML config.
The mapping reference must be local, such as :docs/readme or aurl:///docs/readme.
Uses the machine-global config by default. Use --local for current-directory config.`);
  } else if (commandName === "unmap") {
    console.log(`Usage:
  aurl unmap <ref> [--local|--config <path>]

Remove an exact mapping from YAML config without deleting its target content.
Uses the machine-global config by default.`);
  } else if (commandName === "help" || isHelpOption(commandName)) {
    printHelp();
  } else {
    throw new AurlError("unknown-command", `unknown command: ${commandName}`);
  }
}
