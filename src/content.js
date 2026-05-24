import { AurlError } from "./aurl-error.js";

const METADATA_START = "<aurl-metadata";
const METADATA_END = "</aurl-metadata>";

export function parseAurlContent(content) {
  if (typeof content !== "string") {
    throw new AurlError("invalid-input", "content must be a string");
  }

  if (!startsWithMetadataBlock(content)) {
    return {
      metadata: { thumbnail: null },
      content,
      hasMetadata: false
    };
  }

  const endIndex = content.indexOf(METADATA_END);
  if (endIndex === -1) {
    throw new AurlError("invalid-input", "aurl metadata block is missing its closing tag");
  }

  const blockEnd = endIndex + METADATA_END.length;
  const block = content.slice(0, blockEnd);
  const metadata = parseMetadataBlock(block);
  const bodyStart = skipSingleLineBreak(content, blockEnd);

  return {
    metadata,
    content: content.slice(bodyStart),
    hasMetadata: true
  };
}

function startsWithMetadataBlock(content) {
  if (!content.startsWith(METADATA_START)) {
    return false;
  }

  if (content.length === METADATA_START.length) {
    return false;
  }

  const next = content[METADATA_START.length];
  return next === ">" || next === " " || next === "\t" || next === "\r" || next === "\n";
}

function parseMetadataBlock(block) {
  const rootMatch = /^<aurl-metadata(?=[>\s\r\n])[^>]*>([\s\S]*)<\/aurl-metadata>$/.exec(block);
  if (!rootMatch) {
    throw new AurlError("invalid-input", "invalid aurl metadata XML");
  }

  const inner = rootMatch[1];
  const thumbnailMatch = /^\s*(?:<thumbnail>([\s\S]*?)<\/thumbnail>\s*)?$/.exec(inner);
  if (!thumbnailMatch) {
    throw new AurlError("invalid-input", "invalid aurl metadata XML");
  }

  return {
    thumbnail: thumbnailMatch[1] ?? null
  };
}

function skipSingleLineBreak(content, index) {
  if (index >= content.length) {
    return index;
  }

  if (content[index] === "\r") {
    return index + (content[index + 1] === "\n" ? 2 : 1);
  }

  if (content[index] === "\n") {
    return index + 1;
  }

  return index;
}
