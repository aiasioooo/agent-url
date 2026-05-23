import fs from "node:fs";
import path from "node:path";
import { pathToFileURL } from "node:url";
import { AurlError } from "./aurl-error.js";

const CONFIG_NAMES = ["aurl.config.mjs", "aurl.config.js"];

export async function loadConfig(explicitPath = process.env.AURL_CONFIG) {
  const configPath = explicitPath ? path.resolve(explicitPath) : findConfig(process.cwd());

  if (!configPath) {
    throw new AurlError("config-not-found", "no aurl config found");
  }

  const module = await import(`${pathToFileURL(configPath).href}?t=${Date.now()}`);
  const mappings = module.default?.mappings ?? module.mappings ?? module.default ?? [];

  return {
    path: configPath,
    mappings
  };
}

function findConfig(start) {
  let current = path.resolve(start);

  while (true) {
    for (const name of CONFIG_NAMES) {
      const candidate = path.join(current, name);
      if (fs.existsSync(candidate)) {
        return candidate;
      }
    }

    const parent = path.dirname(current);
    if (parent === current) {
      return null;
    }
    current = parent;
  }
}
