import { parseAurlContent } from "./content.js";
import { formatCompactReference, formatCompactReferenceParts } from "./parse.js";

const URL_TAG_RE = /<url\b(?:(?:\s+([^<>]*?))\s*\/>|[^>]*>([\s\S]*?)<\/url>)/g;
const EXPLICIT_AURL_URL_RE = /aurl:\/\/[^\s<>'"]+/g;
const WORD_RE = /[\p{L}\p{N}_]+/gu;
const WHITESPACE_RE = /\s+/gu;

export class AurlContentProcessor {
  constructor(engine, options) {
    this.engine = engine;
    this.options = options;
    this.state = {
      inlineCount: 0,
      inlineThumbnailCount: 0,
      thumbnailCount: 0,
      linkInspectionCount: 0,
      visitedInlineHrefs: new Set()
    };
  }

  async process(content, currentHref) {
    const parsed = parseAurlContent(content);
    return this.processBody(parsed.content, currentHref, this.options.inline, false);
  }

  async processBody(content, currentHref, allowInline, insideInline) {
    let output = "";
    let index = 0;

    for (const match of content.matchAll(URL_TAG_RE)) {
      output += await this.processBareAurls(content.slice(index, match.index), currentHref, allowInline, insideInline);

      const selfRef = match[1];
      const inner = (selfRef != null ? selfRef : match[2]).trim();
      output += await this.tryExpandLink(
        match[0],
        inner,
        currentHref,
        allowInline,
        insideInline,
        true,
        selfRef != null
      );
      index = match.index + match[0].length;
    }

    output += await this.processBareAurls(content.slice(index), currentHref, allowInline, insideInline);
    return output;
  }

  async processBareAurls(content, currentHref, allowInline, insideInline) {
    let output = "";
    let index = 0;

    for (const match of content.matchAll(EXPLICIT_AURL_URL_RE)) {
      const raw = match[0];
      const trimmed = trimTrailingPunctuation(raw);

      output += content.slice(index, match.index);
      output += await this.tryExpandLink(
        trimmed,
        trimmed,
        currentHref,
        allowInline,
        insideInline,
        false,
        false
      );
      output += raw.slice(trimmed.length);
      index = match.index + raw.length;
    }

    output += content.slice(index);
    return output;
  }

  async tryExpandLink(original, referenceText, currentHref, allowInline, insideInline, emitUrlTag, selfClosingUrlTag) {
    if (this.state.linkInspectionCount >= this.options.maxLinkInspections) {
      return original;
    }

    this.state.linkInspectionCount += 1;

    let reference;
    try {
      reference = this.resolveLinkReference(referenceText, currentHref, emitUrlTag);
    } catch {
      return original;
    }

    let raw;
    try {
      raw = await this.engine.readRaw(reference);
    } catch {
      return original;
    }

    let parsed;
    try {
      parsed = parseAurlContent(raw);
    } catch {
      return original;
    }

    const compactReference = escapeHtml(formatCompactReference(reference));
    const linkText = emitUrlTag
      ? (selfClosingUrlTag ? `<url ${compactReference}/>` : `<url>${compactReference}</url>`)
      : original;

    if (allowInline && this.canInline(reference, parsed.content, currentHref)) {
      this.state.inlineCount += 1;
      const previousInlineThumbnailCount = this.state.inlineThumbnailCount;
      const inlineBody = await this.processBody(parsed.content, reference.href, false, true);
      this.state.inlineThumbnailCount = previousInlineThumbnailCount;
      return `${linkText}<inline>${normalizeGeneratedBody(inlineBody)}</inline>`;
    }

    if (parsed.metadata.thumbnail && parsed.metadata.thumbnail.trim() !== "" && this.canShowThumbnail(insideInline)) {
      return `${linkText}<thumbnail>${this.trimPreview(parsed.metadata.thumbnail)}</thumbnail>`;
    }

    return linkText;
  }

  canInline(reference, content, currentHref) {
    if (reference.href === currentHref) {
      return false;
    }

    if (this.state.visitedInlineHrefs.has(reference.href)) {
      return false;
    }

    this.state.visitedInlineHrefs.add(reference.href);

    return this.state.inlineCount < this.options.maxInline &&
      content.length <= this.options.inlineMaxChars &&
      countWords(content) <= this.options.inlineMaxWords;
  }

  canShowThumbnail(insideInline) {
    if (insideInline) {
      if (this.state.inlineThumbnailCount >= this.options.maxInlineThumbnails) {
        return false;
      }

      this.state.inlineThumbnailCount += 1;
      return true;
    }

    if (this.state.thumbnailCount >= this.options.maxThumbnails) {
      return false;
    }

    this.state.thumbnailCount += 1;
    return true;
  }

  trimPreview(value) {
    const normalized = normalizeGeneratedBody(value);
    if (normalized.length <= this.options.thumbnailMaxChars && countWords(normalized) <= this.options.thumbnailMaxWords) {
      return escapeHtml(normalized);
    }

    const words = Array.from(normalized.matchAll(WORD_RE), (match) => match[0]).slice(0, this.options.thumbnailMaxWords);
    let limited = words.length === 0 ? normalized : words.join(" ");

    if (limited.length > this.options.thumbnailMaxChars) {
      limited = limited.slice(0, this.options.thumbnailMaxChars).trimEnd();
    }

    return escapeHtml(limited);
  }

  resolveLinkReference(referenceText, currentHref, allowRelative) {
    if (!allowRelative || !referenceText.startsWith("/")) {
      return this.engine.parse(referenceText);
    }

    const current = this.engine.parse(currentHref);
    const split = splitLinkReference(referenceText);
    const path = resolveRelativePath(current.path, split.head);
    const compact = formatCompactReferenceParts(current.auth, path, split.queryString, split.fragment);
    return this.engine.parse(compact);
  }
}

function splitLinkReference(value) {
  const hashIndex = value.indexOf("#");
  const beforeHash = hashIndex === -1 ? value : value.slice(0, hashIndex);
  const fragment = hashIndex === -1 ? "" : value.slice(hashIndex + 1);
  const queryIndex = beforeHash.indexOf("?");
  const head = queryIndex === -1 ? beforeHash : beforeHash.slice(0, queryIndex);
  const queryString = queryIndex === -1 ? "" : beforeHash.slice(queryIndex + 1);
  return { head, queryString, fragment };
}

function resolveRelativePath(currentPath, relativePath) {
  if (relativePath.trim() === "") {
    throw new Error("relative link path cannot be empty");
  }

  const trimmed = relativePath.replace(/^\/+/, "");
  if (trimmed === "") {
    throw new Error("relative link path cannot be empty");
  }

  const parts = [];
  const currentParts = currentPath.split("/").filter(Boolean);
  if (currentParts.length > 1) {
    parts.push(...currentParts.slice(0, -1));
  }

  for (const segment of trimmed.split("/").filter(Boolean)) {
    if (segment === ".") {
      continue;
    }

    if (segment === "..") {
      if (parts.length === 0) {
        throw new Error("relative link escapes root");
      }

      parts.pop();
      continue;
    }

    parts.push(segment);
  }

  return parts.join("/");
}

function countWords(value) {
  return Array.from(value.matchAll(WORD_RE)).length;
}

function normalizeGeneratedBody(value) {
  return value.trim().replace(WHITESPACE_RE, " ");
}

function trimTrailingPunctuation(value) {
  let end = value.length;
  while (end > 0 && ".,;)]}".includes(value[end - 1])) {
    end -= 1;
  }

  return value.slice(0, end);
}

function escapeHtml(value) {
  return value
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll("\"", "&quot;")
    .replaceAll("'", "&#39;");
}
