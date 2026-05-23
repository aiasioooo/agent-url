#!/usr/bin/env node
import process from "node:process";
import { AurlError } from "../src/aurl-error.js";
import { createAurlEngine } from "../src/engine.js";
import { loadConfig } from "../src/config.js";
import { parseAurl } from "../src/parse.js";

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
  if (!cmd || cmd === "help" || cmd === "--help" || cmd === "-h") {
    printHelp();
    return;
  }

  if (cmd === "parse") {
    const ref = requireRef(args);
    printJson(parseAurl(ref));
    return;
  }

  const { mappings } = await loadConfig();
  const engine = createAurlEngine(mappings);

  if (cmd === "explain") {
    printJson(engine.explain(requireRef(args)));
  } else if (cmd === "read") {
    process.stdout.write(await engine.read(requireRef(args)));
  } else if (cmd === "write") {
    const ref = requireRef(args);
    const text = await readWriteText(args.slice(1));
    printJson(await engine.write(ref, text));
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

function printHelp() {
  console.log(`aurl commands:
  aurl parse <ref>
  aurl explain <ref>
  aurl read <ref>
  aurl write <ref> --text <text>
  aurl write <ref> --stdin`);
}
