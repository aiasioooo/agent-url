import { AurlError } from "./aurl-error.js";

const AIDOC_SCHEME = "aidoc://";

export function parseAurl(input) {
  if (typeof input !== "string" || input.trim() === "") {
    throw new AurlError("invalid-input", "aurl input must be a non-empty string");
  }

  const raw = input.trim();
  let parsed;

  if (raw.startsWith(AIDOC_SCHEME)) {
    parsed = parseAidocUrl(raw);
  } else if (raw.startsWith("://")) {
    parsed = parseAuthorityPath(raw.slice(3), null);
  } else if (raw.startsWith(":")) {
    parsed = parseLocalShorthand(raw.slice(1));
  } else if (hasScheme(raw)) {
    throw new AurlError("unsupported-scheme", `unsupported URL scheme in ${raw}`);
  } else {
    parsed = parseAuthorityPath(raw, undefined);
  }

  const path = normalizeLogicalPath(parsed.path);

  return {
    auth: parsed.auth ?? null,
    path,
    query: parsed.query,
    fragment: parsed.fragment,
    isLocal: parsed.auth == null,
    href: formatAidocHref(parsed.auth ?? null, path, parsed.query, parsed.fragment)
  };
}

export function normalizeLogicalPath(path) {
  let value = path ?? "";

  value = value.replace(/^\/+/, "");
  value = value.replace(/\/+$/, "");

  if (value === "") {
    return "";
  }

  if (value.includes("\\")) {
    throw new AurlError("invalid-path", "logical paths must use / separators");
  }

  const segments = value.split("/");
  for (const segment of segments) {
    if (segment === "" || segment === "." || segment === "..") {
      throw new AurlError("invalid-path", `invalid logical path segment: ${segment || "(empty)"}`);
    }
  }

  return segments.map(decodePathSegment).join("/");
}

export function sameAuth(left, right) {
  return (left ?? null) === (right ?? null);
}

function parseAidocUrl(raw) {
  let url;
  try {
    url = new URL(raw);
  } catch {
    throw new AurlError("invalid-url", `invalid aidoc URL: ${raw}`);
  }

  if (url.protocol !== "aidoc:") {
    throw new AurlError("unsupported-scheme", `unsupported URL scheme: ${url.protocol}`);
  }

  return {
    auth: url.hostname || null,
    path: url.pathname,
    query: url.searchParams,
    fragment: url.hash ? url.hash.slice(1) : ""
  };
}

function parseLocalShorthand(rest) {
  const split = splitQueryFragment(rest);
  return {
    auth: null,
    path: split.head,
    query: split.query,
    fragment: split.fragment
  };
}

function parseAuthorityPath(value, forcedAuth) {
  const split = splitQueryFragment(value);
  const slash = split.head.indexOf("/");

  if (forcedAuth === null) {
    return {
      auth: null,
      path: split.head,
      query: split.query,
      fragment: split.fragment
    };
  }

  const auth = slash === -1 ? split.head : split.head.slice(0, slash);
  const path = slash === -1 ? "" : split.head.slice(slash + 1);

  if (auth === "") {
    throw new AurlError("invalid-auth", "auth cannot be empty in auth shorthand");
  }

  return {
    auth,
    path,
    query: split.query,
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

  return {
    head,
    query: new URLSearchParams(queryString),
    fragment
  };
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

function formatAidocHref(auth, path, query, fragment) {
  const encodedPath = path
    .split("/")
    .filter(Boolean)
    .map(encodeURIComponent)
    .join("/");
  const base = auth == null ? `aidoc:///${encodedPath}` : `aidoc://${auth}${encodedPath ? `/${encodedPath}` : ""}`;
  const search = query?.toString() ? `?${query.toString()}` : "";
  const hash = fragment ? `#${fragment}` : "";
  return `${base}${search}${hash}`;
}
