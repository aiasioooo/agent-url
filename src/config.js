import fs from "node:fs";
import fsp from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { parse, stringify } from "yaml";
import { AurlError } from "./aurl-error.js";

export const CONFIG_NAMES = ["aurl.config.yaml", "aurl.config.yml"];

export function getMachineGlobalConfigPath() {
  if (process.platform === "win32") {
    return path.join(process.env.ProgramData ?? "C:\\ProgramData", "aurl", CONFIG_NAMES[0]);
  }

  return path.join(path.parse(os.homedir()).root, "etc", "aurl", CONFIG_NAMES[0]);
}

export async function loadConfig(explicitPath = null) {
  const configPath = findConfigPath(explicitPath);

  if (!configPath) {
    throw new AurlError("config-not-found", "no aurl config found");
  }

  if (!fs.existsSync(configPath)) {
    throw new AurlError("config-not-found", `no aurl config found at ${configPath}`);
  }

  const text = await fsp.readFile(configPath, "utf8");

  try {
    const parsed = parse(text) ?? {};
    const mappings = Array.isArray(parsed) ? parsed : (parsed.mappings ?? []);
    return {
      path: configPath,
      mappings
    };
  } catch (error) {
    throw new AurlError("invalid-config", `invalid YAML config: ${error.message}`);
  }
}

export async function loadOrCreateConfig(explicitPath = null) {
  const configPath = findConfigPath(explicitPath) ?? path.join(process.cwd(), CONFIG_NAMES[0]);

  if (!fs.existsSync(configPath)) {
    return {
      path: configPath,
      mappings: []
    };
  }

  return loadConfig(configPath);
}

export async function saveConfig(configPath, mappings) {
  const yaml = stringify({ mappings: mappings.map(serializeMapping) });
  const directory = path.dirname(configPath);
  if (directory) {
    await fsp.mkdir(directory, { recursive: true });
  }
  await fsp.writeFile(configPath, yaml, "utf8");
}

export function findConfigPath(explicitPath = null, start = process.cwd()) {
  return explicitPath ? path.resolve(explicitPath) : findConfig(start);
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

function serializeMapping(mapping) {
  const output = {};

  for (const [key, value] of Object.entries(mapping)) {
    if (value !== null && value !== undefined && key !== "key" && key !== "root" && key !== "filePath") {
      output[key] = value;
    }
  }

  return output;
}
