import fs from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import assert from "node:assert/strict";
import { createAurlEngine } from "../src/engine.js";
import { parseAurl } from "../src/parse.js";

test("parses local shorthand and full local URL as equivalent", () => {
  assert.deepEqual(stripUnstable(parseAurl(":docs")), stripUnstable(parseAurl("aidoc:///docs")));
  assert.equal(parseAurl(":docs").auth, null);
  assert.equal(parseAurl(":docs").path, "docs");
});

test("parses auth shorthand and full auth URL as equivalent", () => {
  assert.deepEqual(stripUnstable(parseAurl("auth/docs")), stripUnstable(parseAurl("aidoc://auth/docs")));
  assert.equal(parseAurl("auth").auth, "auth");
  assert.equal(parseAurl("auth").path, "");
});

test("trailing slashes are normalized away", () => {
  assert.equal(parseAurl(":docs/").path, "docs");
  assert.equal(parseAurl("aidoc://auth/docs/").path, "docs");
  assert.equal(parseAurl("aidoc://auth/").path, "");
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
  assert.equal(await engine.read(":docs/dir1/other").catch((error) => error.code), "ENOENT");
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

function stripUnstable(parsed) {
  return {
    auth: parsed.auth,
    path: parsed.path,
    query: parsed.query.toString(),
    fragment: parsed.fragment,
    isLocal: parsed.isLocal,
    href: parsed.href
  };
}

async function tempDir() {
  return fs.mkdtemp(path.join(os.tmpdir(), "aurl-"));
}
