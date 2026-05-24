import fs from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import assert from "node:assert/strict";
import { loadConfig, saveConfig } from "../src/config.js";
import { parseAurlContent } from "../src/content.js";
import { createAurlEngine } from "../src/engine.js";
import { parseAurl } from "../src/parse.js";

test("parses local shorthand and full local URL as equivalent", () => {
  assert.deepEqual(stripUnstable(parseAurl(":docs")), stripUnstable(parseAurl("aurl:///docs")));
  assert.equal(parseAurl(":docs").auth, null);
  assert.equal(parseAurl(":docs").path, "docs");
});

test("parses auth shorthand and full auth URL as equivalent", () => {
  assert.deepEqual(stripUnstable(parseAurl("auth/docs")), stripUnstable(parseAurl("aurl://auth/docs")));
  assert.equal(parseAurl("auth").auth, "auth");
  assert.equal(parseAurl("auth").path, "");
});

test("rejects removed legacy scheme", () => {
  assert.throws(() => parseAurl("aidoc:///docs"));
});

test("rejects colon-prefixed path segments", () => {
  assert.throws(() => parseAurl("::test"));
  assert.throws(() => parseAurl("aurl:///%3Atest"));
  assert.throws(() => parseAurl(":docs/:test"));
});

test("trailing slashes are normalized away", () => {
  assert.equal(parseAurl(":docs/").path, "docs");
  assert.equal(parseAurl("aurl://auth/docs/").path, "docs");
  assert.equal(parseAurl("aurl://auth/").path, "");
});

test("query and fragment do not affect mapping lookup", () => {
  const engine = createAurlEngine([{ type: "text", path: "docs/file1", text: "hello" }]);
  assert.equal(engine.resolve(":docs/file1?x=1#part").mapping.key, "docs/file1");
});

test("exact mapping overrides directory child mapping", async () => {
  const root = await tempDir();
  await fs.writeFile(path.join(root, "file1"), "from dir");
  const engine = createAurlEngine([
    { type: "dir", path: "docs/dir1", target: root, read: true, write: true },
    { type: "text", path: "docs/dir1/file1", text: "exact" }
  ]);

  assert.equal(await engine.read(":docs/dir1/file1"), "exact");
  await assert.rejects(() => engine.read(":docs/dir1/other"), /ENOENT/);
});

test("only directory mappings consume suffixes", () => {
  const engine = createAurlEngine([{ type: "file", path: "docs/file1", target: "file1.txt" }]);
  assert.throws(() => engine.resolve(":docs/file1/anything"), /no aurl mapping/);
});

test("file and directory writes set text content", async () => {
  const root = await tempDir();
  const exactFile = path.join(root, "exact.txt");
  const engine = createAurlEngine([
    { type: "dir", path: "docs", target: root, write: true },
    { type: "file", path: "single", target: exactFile, write: true }
  ]);

  await engine.write(":docs/a.txt", "dir text");
  await engine.write(":single", "file text");

  assert.equal(await fs.readFile(path.join(root, "a.txt"), "utf8"), "dir text");
  assert.equal(await fs.readFile(exactFile, "utf8"), "file text");
});

test("text mappings can be writable runtime values", async () => {
  const engine = createAurlEngine([{ type: "text", path: "state", text: "before", write: true }]);

  await engine.write(":state", "after");

  assert.equal(await engine.read(":state"), "after");
});

test("url mappings are read-only", async () => {
  const engine = createAurlEngine([{ type: "url", path: "remote", url: "https://example.com", write: true }]);
  await assert.rejects(() => engine.write(":remote", "nope"), /not writable/);
});

test("file and directory mappings must be local", () => {
  assert.throws(() => createAurlEngine([{ type: "file", auth: "team", path: "doc", target: "doc.txt" }]), /must be local/);
  assert.throws(() => createAurlEngine([{ type: "dir", auth: "team", path: "docs", target: "." }]), /must be local/);
});

test("YAML config loads mappings", async () => {
  const root = await tempDir();
  const configPath = path.join(root, "aurl.config.yaml");
  await fs.writeFile(configPath, [
    "mappings:",
    "  - type: text",
    "    path: docs/one",
    "    text: hello",
    "  - type: dir",
    "    path: docs",
    `    target: ${yamlScalar(path.join(root, "docs"))}`,
    "    write: true"
  ].join("\n"));

  const config = await loadConfig(configPath);

  assert.equal(config.path, configPath);
  assert.equal(config.mappings.length, 2);
  assert.equal(config.mappings[0].type, "text");
  assert.equal(config.mappings[1].write, true);
});

test("YAML config saves mappings", async () => {
  const root = await tempDir();
  const configPath = path.join(root, "aurl.config.yaml");
  const mappings = [
    { type: "text", path: "docs/file1", text: "hello", write: true },
    { type: "dir", path: "docs", target: path.join(root, "docs") }
  ];

  await saveConfig(configPath, mappings);
  const loaded = await loadConfig(configPath);

  assert.deepEqual(loaded.mappings, mappings);
});

test("content parser reads leading metadata block", () => {
  const parsed = parseAurlContent(
    "<aurl-metadata>\r\n" +
    "  <thumbnail>thumb.png</thumbnail>\r\n" +
    "</aurl-metadata>\r\n" +
    "# Title\r\n\r\n" +
    "Body text"
  );

  assert.equal(parsed.hasMetadata, true);
  assert.equal(parsed.metadata.thumbnail, "thumb.png");
  assert.equal(parsed.content, "# Title\r\n\r\nBody text");
});

test("content parser leaves content unchanged without metadata block", () => {
  const content = "Intro\r\n<aurl-metadata><thumbnail>late.png</thumbnail></aurl-metadata>";
  const parsed = parseAurlContent(content);

  assert.equal(parsed.hasMetadata, false);
  assert.equal(parsed.metadata.thumbnail, null);
  assert.equal(parsed.content, content);
});

test("content parser rejects malformed metadata block", () => {
  assert.throws(() => parseAurlContent("<aurl-metadata><thumbnail>x</aurl-metadata>\nBody"));
});

test("engine reads parsed content", async () => {
  const engine = createAurlEngine([
    {
      type: "text",
      path: "doc",
      text: "<aurl-metadata><thumbnail>cover.jpg</thumbnail></aurl-metadata>\nBody"
    }
  ]);

  const parsed = await engine.readContent(":doc");

  assert.equal(parsed.hasMetadata, true);
  assert.equal(parsed.metadata.thumbnail, "cover.jpg");
  assert.equal(parsed.content, "Body");
});

test("default read processes aurl links", async () => {
  const engine = createAurlEngine([
    {
      type: "text",
      path: "main",
      text: "<aurl-metadata><thumbnail>main.png</thumbnail></aurl-metadata>\nSee aurl:///child"
    },
    {
      type: "text",
      path: "child",
      text: "<aurl-metadata><thumbnail>one two three</thumbnail></aurl-metadata>\nChild body"
    }
  ]);

  const read = await engine.read(":main");

  assert.equal(read, "See aurl:///child<thumbnail>one two three</thumbnail>");
});

test("raw read processes only metadata", async () => {
  const providerText = "<aurl-metadata><thumbnail>main.png</thumbnail></aurl-metadata>\n" +
    "See aurl:///child<inline>old</inline>";
  const engine = createAurlEngine([
    { type: "text", path: "main", text: providerText }
  ]);

  const read = await engine.read(":main", { raw: true });

  assert.equal(read, "See aurl:///child<inline>old</inline>");
});

test("raw read with metadata returns provider text", async () => {
  const providerText = "<aurl-metadata><thumbnail>main.png</thumbnail></aurl-metadata>\nBody";
  const engine = createAurlEngine([
    { type: "text", path: "main", text: providerText }
  ]);

  const read = await engine.read(":main", { raw: true, includeMetadata: true });

  assert.equal(read, providerText);
});

test("query parameters do not configure read options", async () => {
  const providerText = "<aurl-metadata><thumbnail>main.png</thumbnail></aurl-metadata>\nBody";
  const engine = createAurlEngine([
    { type: "text", path: "main", text: providerText }
  ]);

  const read = await engine.read(":main?raw=true&metadata=true");

  assert.equal(read, "Body");
});

test("invalid aurl links preserve surrounding tags", async () => {
  const engine = createAurlEngine([
    {
      type: "text",
      path: "main",
      text: "A <url>aurl:///missing</url><thumbnail>old</thumbnail> B"
    }
  ]);

  const read = await engine.read(":main");

  assert.equal(read, "A <url>aurl:///missing</url><thumbnail>old</thumbnail> B");
});

test("inline read embeds short linked content", async () => {
  const engine = createAurlEngine([
    { type: "text", path: "main", text: "See <url>aurl:///child</url>" },
    { type: "text", path: "child", text: "Small child" }
  ]);

  const read = await engine.read(":main", { inline: true });

  assert.equal(read, "See <url>:child</url><inline>Small child</inline>");
});

test("link tags use compact refs and resolve relative paths", async () => {
  const localEngine = createAurlEngine([
    { type: "text", path: "docs/main", text: "See <url>/child</url> and <url>/../shared</url>" },
    { type: "text", path: "docs/child", text: "<aurl-metadata><thumbnail>child thumb</thumbnail></aurl-metadata>\nChild" },
    { type: "text", path: "shared", text: "<aurl-metadata><thumbnail>shared thumb</thumbnail></aurl-metadata>\nShared" }
  ]);

  const localRead = await localEngine.read(":docs/main");

  assert.equal(localRead, "See <url>:docs/child</url><thumbnail>child thumb</thumbnail> and <url>:shared</url><thumbnail>shared thumb</thumbnail>");

  const authEngine = createAurlEngine([
    { type: "text", auth: "team", path: "docs/main", text: "See <url>/child</url>" },
    { type: "text", auth: "team", path: "docs/child", text: "<aurl-metadata><thumbnail>team thumb</thumbnail></aurl-metadata>\nChild" }
  ]);

  const authRead = await authEngine.read("team/docs/main");

  assert.equal(authRead, "See <url>team/docs/child</url><thumbnail>team thumb</thumbnail>");

  const normalEngine = createAurlEngine([
    { type: "text", path: "main", text: "See <url>child</url>" },
    { type: "text", auth: "child", path: "", text: "<aurl-metadata><thumbnail>auth thumb</thumbnail></aurl-metadata>\nChild auth" }
  ]);

  const normalRead = await normalEngine.read(":main");

  assert.equal(normalRead, "See <url>child</url><thumbnail>auth thumb</thumbnail>");
});

test("self closing link tags process references", async () => {
  const engine = createAurlEngine([
    {
      type: "text",
      path: "docs/main",
      text: "A <url /child/> B <url :shared/> C <url />"
    },
    { type: "text", path: "docs/child", text: "<aurl-metadata><thumbnail>child</thumbnail></aurl-metadata>\nChild" },
    { type: "text", path: "shared", text: "<aurl-metadata><thumbnail>shared</thumbnail></aurl-metadata>\nShared" }
  ]);

  const read = await engine.read(":docs/main");

  assert.equal(read, "A <url :docs/child/><thumbnail>child</thumbnail> B <url :shared/><thumbnail>shared</thumbnail> C <url />");
});

test("generated inline and thumbnail output collapses line breaks", async () => {
  const engine = createAurlEngine([
    { type: "text", path: "main", text: "See <url>aurl:///child</url>" },
    {
      type: "text",
      path: "child",
      text: "Line one\r\nLine two\r\n<url>aurl:///thumb</url>"
    },
    {
      type: "text",
      path: "thumb",
      text: "<aurl-metadata><thumbnail>thumb\r\ntext</thumbnail></aurl-metadata>\nBody"
    }
  ]);

  const read = await engine.read(":main", { inline: true });

  assert.equal(read, "See <url>:child</url><inline>Line one Line two <url>:thumb</url></inline>");
});

test("default read limits thumbnails per output", async () => {
  const mappings = [
    {
      type: "text",
      path: "main",
      text: Array.from({ length: 21 }, (_, index) => `aurl:///child${index + 1}`).join(" ")
    }
  ];

  for (let index = 1; index <= 21; index += 1) {
    mappings.push({
      type: "text",
      path: `child${index}`,
      text: `<aurl-metadata><thumbnail>thumb ${index}</thumbnail></aurl-metadata>\nBody ${index}`
    });
  }

  const engine = createAurlEngine(mappings);
  const read = await engine.read(":main");

  assert.equal(countOccurrences(read, "<thumbnail>"), 20);
  assert.equal(read.includes("aurl:///child21"), true);
  assert.equal(read.includes("<thumbnail>thumb 21</thumbnail>"), false);
});

test("read limits link inspections per call", async () => {
  const engine = createAurlEngine([
    { type: "text", path: "main", text: "aurl:///a aurl:///b aurl:///c" },
    { type: "text", path: "a", text: "<aurl-metadata><thumbnail>A</thumbnail></aurl-metadata>\nA body" },
    { type: "text", path: "b", text: "<aurl-metadata><thumbnail>B</thumbnail></aurl-metadata>\nB body" },
    { type: "text", path: "c", text: "<aurl-metadata><thumbnail>C</thumbnail></aurl-metadata>\nC body" }
  ]);

  const read = await engine.read(":main", { maxLinkInspections: 2 });

  assert.equal(read, "aurl:///a<thumbnail>A</thumbnail> aurl:///b<thumbnail>B</thumbnail> aurl:///c");
});

test("delete removes file and directory child content", async () => {
  const root = await tempDir();
  const childPath = path.join(root, "child.txt");
  const filePath = path.join(root, "exact.txt");
  await fs.writeFile(childPath, "child");
  await fs.writeFile(filePath, "exact");

  const engine = createAurlEngine([
    { type: "dir", path: "docs", target: root, write: true },
    { type: "file", path: "single", target: filePath, write: true }
  ]);

  const dirDelete = await engine.delete(":docs/child.txt");
  const fileDelete = await engine.delete(":single");

  assert.equal(dirDelete.deleted, true);
  assert.equal(fileDelete.deleted, true);
  await assert.rejects(() => fs.access(childPath));
  await assert.rejects(() => fs.access(filePath));
});

test("delete clears writable text content", async () => {
  const engine = createAurlEngine([
    { type: "text", path: "state", text: "before", write: true }
  ]);

  const result = await engine.delete(":state");

  assert.equal(result.deleted, true);
  assert.equal(await engine.read(":state", { raw: true, includeMetadata: true }), "");
});

test("delete rejects URL mappings and directory roots", async () => {
  const root = await tempDir();
  const engine = createAurlEngine([
    { type: "url", path: "remote", url: "https://example.com" },
    { type: "dir", path: "docs", target: root, write: true }
  ]);

  await assert.rejects(() => engine.delete(":remote"), /not writable/);
  await assert.rejects(() => engine.delete(":docs"), /require a child path to delete a file/);
});

function stripUnstable(parsed) {
  return {
    auth: parsed.auth,
    path: parsed.path,
    query: parsed.query.toString(),
    queryString: parsed.queryString,
    fragment: parsed.fragment,
    isLocal: parsed.isLocal,
    href: parsed.href
  };
}

async function tempDir() {
  return fs.mkdtemp(path.join(os.tmpdir(), "aurl-"));
}

function countOccurrences(value, search) {
  return value.split(search).length - 1;
}

function yamlScalar(value) {
  return JSON.stringify(value);
}
