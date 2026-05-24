import { AurlError } from "./aurl-error.js";

const AURL_SCHEME = "aurl://";

export function parseAurl(input) {
  if (typeof input !== "string" || input.trim() === "") {
    throw new AurlError("invalid-input", "aurl input must be a non-empty string");
  }

  const raw = input.trim();
  let parsed;

  if (raw.startsWith(AURL_SCHEME)) {
    parsed = parseAurlUrl(raw);
  } else if (raw.startsWith("://")) {
    parsed = parseAuthorityPath(raw.slice(3), true);
  } else if (raw.startsWith(":")) {
    parsed = parseLocalShorthand(raw.slice(1));
  } else if (hasScheme(raw)) {
    throw new AurlError("unsupported-scheme", `unsupported URL scheme in ${raw}`);
  } else {
    parsed = parseAuthorityPath(raw, false);
  }

  const path = normalizeLogicalPath(parsed.path);
  const auth = parsed.auth ?? null;

  return {
    auth,
    path,
    query: new URLSearchParams(parsed.queryString),
    queryString: parsed.queryString,
    fragment: parsed.fragment,
    isLocal: auth == null,
    href: formatAurlHref(auth, path, parsed.queryString, parsed.fragment)
  };
}

export function normalizeLogicalPath(input) {
  let value = input ?? "";

  value = value.replace(/^\/+/, "");
  value = value.replace(/\/+$/, "");

  if (value === "") {
    return "";
  }

  if (value.includes("\\")) {
    throw new AurlError("invalid-path", "logical paths must use / separators");
  }

  const segments = value.split("/");
  const normalized = [];

  for (const segment of segments) {
    if (segment === "") {
      throw new AurlError("invalid-path", "invalid logical path segment: (empty)");
    }

    const decoded = decodePathSegment(segment);
    if (decoded === "." || decoded === ".." || decoded.startsWith(":")) {
      throw new AurlError("invalid-path", `invalid logical path segment: ${decoded}`);
    }

    normalized.push(decoded);
  }

  return normalized.join("/");
}

export function sameAuth(left, right) {
  return (left ?? null) === (right ?? null);
}

export function formatCompactReference(reference) {
  return formatCompactReferenceParts(
    reference.auth ?? null,
    reference.path ?? "",
    reference.queryString ?? reference.query?.toString() ?? "",
    reference.fragment ?? ""
  );
}

export function formatCompactReferenceParts(auth, path, queryString = "", fragment = "") {
  let output;

  if (auth == null) {
    output = `:${path}`;
  } else {
    output = path ? `${auth}/${path}` : auth;
  }

  if (queryString) {
    output += `?${queryString}`;
  }

  if (fragment) {
    output += `#${fragment}`;
  }

  return output;
}

function parseAurlUrl(raw) {
  let url;
  try {
    url = new URL(raw);
  } catch {
    throw new AurlError("invalid-url", `invalid aurl URL: ${raw}`);
  }

  if (url.protocol.toLowerCase() !== "aurl:") {
    throw new AurlError("unsupported-scheme", `unsupported URL scheme: ${url.protocol}`);
  }

  return {
    auth: url.hostname || null,
    path: url.pathname,
    queryString: url.search.startsWith("?") ? url.search.slice(1) : "",
    fragment: url.hash.startsWith("#") ? url.hash.slice(1) : ""
  };
}

function parseLocalShorthand(rest) {
  const split = splitQueryFragment(rest);
  return {
    auth: null,
    path: split.head,
    queryString: split.queryString,
    fragment: split.fragment
  };
}

function parseAuthorityPath(value, forcedLocal) {
  const split = splitQueryFragment(value);

  if (forcedLocal) {
    return {
      auth: null,
      path: split.head,
      queryString: split.queryString,
      fragment: split.fragment
    };
  }

  const slash = split.head.indexOf("/");
  const auth = slash === -1 ? split.head : split.head.slice(0, slash);
  const path = slash === -1 ? "" : split.head.slice(slash + 1);

  if (auth === "") {
    throw new AurlError("invalid-auth", "auth cannot be empty in auth shorthand");
  }

  return {
    auth,
    path,
    queryString: split.queryString,
    fragment: split.fragment
  };
}

function splitQueryFragment(value) {
  const hashIndex = value.indexOf("#");
  const beforeHash = hashIndex === -1 ? value : value.slice(0, hashIndex);
  const fragment = hashIndex === -1 ? "" : value.slice(hashIndex + 1);
  const queryIndex = beforeHash.indexOf("?");
  const head = queryIndex === -1 ? beforeHash : beforeHash.slice(0, queryIndex);
  const queryString = queryIndex === -1 ? "" : beforeHash.slice(queryIndex + 1);

  return { head, queryString, fragment };
}

function hasScheme(value) {
  return /^[A-Za-z][A-Za-z0-9+.-]*:/.test(value);
}

function decodePathSegment(segment) {
  try {
    return decodeURIComponent(segment);
  } catch {
    throw new AurlError("invalid-path", `invalid percent encoding in path segment: ${segment}`);
  }
}

function formatAurlHref(auth, path, queryString, fragment) {
  const encodedPath = path
    .split("/")
    .filter(Boolean)
    .map(encodeURIComponent)
    .join("/");
  const base = auth == null ? `aurl:///${encodedPath}` : `aurl://${auth}${encodedPath ? `/${encodedPath}` : ""}`;
  const search = queryString ? `?${queryString}` : "";
  const hash = fragment ? `#${fragment}` : "";
  return `${base}${search}${hash}`;
}
