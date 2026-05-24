import fs from "node:fs/promises";
import path from "node:path";
import { AurlError } from "./aurl-error.js";
import { parseAurlContent } from "./content.js";
import { AurlContentProcessor } from "./content-processor.js";
import { normalizeLogicalPath, parseAurl, sameAuth } from "./parse.js";

const READABLE_TYPES = new Set(["dir", "file", "text", "url"]);
const WRITABLE_TYPES = new Set(["dir", "file", "text"]);

const DEFAULT_READ_OPTIONS = Object.freeze({
  raw: false,
  includeMetadata: false,
  inline: false,
  inlineMaxChars: 350,
  inlineMaxWords: 60,
  maxInline: 5,
  thumbnailMaxWords: 20,
  thumbnailMaxChars: 100,
  maxThumbnails: 20,
  maxInlineThumbnails: 0,
  maxLinkInspections: 50
});

export class AurlEngine {
  constructor(mappings = []) {
    this.mappings = normalizeMappings(mappings);
  }

  parse(input) {
    return parseAurl(input);
  }

  resolve(input) {
    const ref = typeof input === "string" ? parseAurl(input) : input;
    const exact = this.mappings.find((mapping) => sameAuth(mapping.auth, ref.auth) && mapping.key === ref.path);

    if (exact) {
      return buildResolution(ref, exact, "", true);
    }

    const dir = this.mappings
      .filter((mapping) => mapping.type === "dir" && sameAuth(mapping.auth, ref.auth) && isDirParent(mapping.key, ref.path))
      .sort((left, right) => right.key.length - left.key.length)[0];

    if (!dir) {
      throw new AurlError("not-found", `no aurl mapping found for ${ref.href}`);
    }

    const suffix = dir.key === "" ? ref.path : ref.path.slice(dir.key.length + 1);
    return buildResolution(ref, dir, suffix, false);
  }

  explain(input) {
    const resolution = this.resolve(input);
    const info = {
      href: resolution.ref.href,
      auth: resolution.ref.auth,
      path: resolution.ref.path,
      type: resolution.mapping.type,
      mapping: resolution.mapping.key,
      exact: resolution.exact,
      readable: resolution.readable,
      writable: resolution.writable
    };

    if (resolution.filePath) {
      info.filePath = resolution.filePath;
    }

    if (resolution.url) {
      info.url = resolution.url;
    }

    return info;
  }

  async read(input, options = null) {
    const ref = typeof input === "string" ? parseAurl(input) : input;
    const effectiveOptions = buildReadOptions(options);
    const raw = await this.readRaw(ref);

    if (effectiveOptions.raw) {
      return effectiveOptions.includeMetadata
        ? raw
        : parseAurlContent(raw).content;
    }

    const processor = new AurlContentProcessor(this, effectiveOptions);
    return processor.process(raw, ref.href);
  }

  async readRaw(input) {
    const ref = typeof input === "string" ? parseAurl(input) : input;
    const resolution = this.resolve(ref);
    ensureReadable(resolution);

    if (resolution.mapping.type === "text") {
      return resolution.mapping.text;
    }

    if (resolution.mapping.type === "url") {
      const response = await fetch(resolution.url);
      if (!response.ok) {
        throw new AurlError("http-error", `GET ${resolution.url} returned ${response.status}`);
      }
      return response.text();
    }

    if (resolution.mapping.type === "file" || resolution.mapping.type === "dir") {
      if (!resolution.filePath) {
        throw new AurlError("not-readable", "directory mappings require a child path to read a file");
      }
      return fs.readFile(resolution.filePath, "utf8");
    }

    throw new AurlError("not-readable", `unsupported mapping type: ${resolution.mapping.type}`);
  }

  async readContent(input) {
    return parseAurlContent(await this.readRaw(input));
  }

  async write(input, text) {
    if (typeof text !== "string") {
      throw new AurlError("invalid-input", "write content must be a string");
    }

    const resolution = this.resolve(input);
    ensureWritable(resolution);

    if (resolution.mapping.type === "text") {
      resolution.mapping.text = text;
      return { type: "text", path: resolution.mapping.key };
    }

    if (resolution.mapping.type === "file" || resolution.mapping.type === "dir") {
      if (!resolution.filePath) {
        throw new AurlError("not-writable", "directory mappings require a child path to write a file");
      }
      await atomicWriteFile(resolution.filePath, text);
      return { type: "file", filePath: resolution.filePath };
    }

    throw new AurlError("not-writable", `unsupported writable mapping type: ${resolution.mapping.type}`);
  }

  async delete(input) {
    const resolution = this.resolve(input);
    ensureWritable(resolution);

    if (resolution.mapping.type === "text") {
      const hadContent = resolution.mapping.text.length > 0;
      resolution.mapping.text = "";
      return {
        type: "text",
        path: resolution.mapping.key,
        deleted: hadContent
      };
    }

    if (resolution.mapping.type === "file" || resolution.mapping.type === "dir") {
      if (!resolution.filePath) {
        throw new AurlError("not-writable", "directory mappings require a child path to delete a file");
      }

      try {
        await fs.access(resolution.filePath);
      } catch {
        throw new AurlError("not-found", `file not found: ${resolution.filePath}`);
      }

      await fs.unlink(resolution.filePath);
      return {
        type: "file",
        filePath: resolution.filePath,
        deleted: true
      };
    }

    throw new AurlError("not-writable", `unsupported deletable mapping type: ${resolution.mapping.type}`);
  }
}

export function createAurlEngine(mappings) {
  return new AurlEngine(mappings);
}

function normalizeMappings(mappings) {
  if (!Array.isArray(mappings)) {
    throw new AurlError("invalid-config", "mappings must be an array");
  }

  return mappings.map((mapping, index) => {
    if (!mapping || typeof mapping !== "object") {
      throw new AurlError("invalid-config", `mapping ${index} must be an object`);
    }

    const type = mapping.type;
    if (!READABLE_TYPES.has(type)) {
      throw new AurlError("invalid-config", `mapping ${index} has unsupported type: ${type}`);
    }

    if ((type === "dir" || type === "file") && mapping.auth != null) {
      throw new AurlError("invalid-config", `${type} mapping ${index} must be local and cannot set auth`);
    }

    const key = normalizeLogicalPath(mapping.path ?? "");
    const auth = mapping.auth ?? null;
    const normalized = {
      ...mapping,
      auth,
      key,
      read: mapping.read !== false,
      write: mapping.write === true
    };

    if (type === "dir") {
      if (!mapping.target) {
        throw new AurlError("invalid-config", `dir mapping ${key} requires a target`);
      }
      normalized.root = path.resolve(mapping.target);
    } else if (type === "file") {
      if (!mapping.target) {
        throw new AurlError("invalid-config", `file mapping ${key} requires a target`);
      }
      normalized.filePath = path.resolve(mapping.target);
    } else if (type === "text") {
      normalized.text = String(mapping.text ?? "");
    } else if (type === "url") {
      if (!mapping.url || !/^https?:\/\//i.test(mapping.url)) {
        throw new AurlError("invalid-config", `url mapping ${key} requires an http/https URL`);
      }
      normalized.url = mapping.url;
      normalized.write = false;
    }

    if (!WRITABLE_TYPES.has(type)) {
      normalized.write = false;
    }

    return normalized;
  });
}

function buildReadOptions(options) {
  return {
    ...DEFAULT_READ_OPTIONS,
    ...(options ?? {})
  };
}

function isDirParent(parent, child) {
  if (parent === "") {
    return child !== "";
  }
  return child.startsWith(`${parent}/`);
}

function buildResolution(ref, mapping, suffix, exact) {
  const resolution = {
    ref,
    mapping,
    suffix,
    exact,
    readable: mapping.read === true,
    writable: mapping.write === true
  };

  if (mapping.type === "dir" && suffix) {
    resolution.filePath = safeJoin(mapping.root, suffix);
  } else if (mapping.type === "file") {
    resolution.filePath = mapping.filePath;
  } else if (mapping.type === "url") {
    resolution.url = mapping.url;
  }

  return resolution;
}

function safeJoin(root, suffix) {
  const resolvedRoot = path.resolve(root);
  const resolved = path.resolve(resolvedRoot, suffix);
  const relative = path.relative(resolvedRoot, resolved);

  if (relative.startsWith("..") || path.isAbsolute(relative)) {
    throw new AurlError("invalid-path", "resolved path escapes mapped directory");
  }

  return resolved;
}

async function atomicWriteFile(filePath, text) {
  const dir = path.dirname(filePath);
  const temp = path.join(dir, `.${path.basename(filePath)}.${process.pid}.${Date.now()}.tmp`);
  await fs.mkdir(dir, { recursive: true });
  await fs.writeFile(temp, text, "utf8");
  await fs.rename(temp, filePath);
}

function ensureReadable(resolution) {
  if (!resolution.readable) {
    throw new AurlError("not-readable", `mapping ${resolution.mapping.key} is not readable`);
  }
}

function ensureWritable(resolution) {
  if (!resolution.writable) {
    throw new AurlError("not-writable", `mapping ${resolution.mapping.key} is not writable`);
  }
}
