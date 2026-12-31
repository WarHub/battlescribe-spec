#!/usr/bin/env node

// har-changed.mjs — Does NR serve a different app than the one an older snapshot recorded?
// Usage: node scripts/har-changed.mjs <old.har> <new.har>
//
// Prints `true` or `false`, and on stderr what differs. The nightly snapshot workflow publishes on `true`.
//
// The files themselves cannot answer that: two recordings of the same site are never the same bytes. Every
// one has its own dates, timings, frame ids and CDN headers. Nor can the responses as a whole, because NR's
// API serves the community's game library, which somebody edits nearly every day. No spec reads it: each
// brings its own game data. When the workflow compared file hashes, it published 27 releases of an
// unchanged client version from October to December 2026, and 26 of them held the app of the one before.

import { readFileSync } from "node:fs";
import { pathToFileURL } from "node:url";

/** With the port, so NR's websocket (:8090) is not one of them. */
const APP_HOSTS = new Set(["newrecruit.eu", "www.newrecruit.eu"]);

/** Whether the URL is part of the app itself: its pages, scripts, styles and assets. */
function isAppUrl(url) {
  const { host, pathname } = new URL(url);
  return APP_HOSTS.has(host) && !pathname.startsWith("/api/");
}

/** The app's responses in a parsed HAR, by request. */
function appResponses(har) {
  const responses = new Map();
  for (const { request, response } of har.log.entries) {
    if (isAppUrl(request.url)) responses.set(`${request.method} ${request.url}`, response);
  }
  return responses;
}

/**
 * What differs between the app in two parsed HARs, a line each; empty when NR serves the same app.
 *
 * A request the browser dropped (status -1: an icon still loading when the recorder moved on) says nothing
 * about NR, so one that either side dropped is left out of the comparison.
 */
function appChanges(oldHar, newHar) {
  const before = appResponses(oldHar);
  const after = appResponses(newHar);
  if (before.size === 0 || after.size === 0) {
    throw new Error(`the ${before.size === 0 ? "old" : "new"} HAR has no response from the NR app`);
  }

  const changes = [];
  for (const key of new Set([...before.keys(), ...after.keys()])) {
    const a = before.get(key);
    const b = after.get(key);
    if (a?.status <= 0 || b?.status <= 0) continue;
    if (!a) changes.push(`added: ${key}`);
    else if (!b) changes.push(`removed: ${key}`);
    else if (a.status !== b.status) changes.push(`status ${a.status} -> ${b.status}: ${key}`);
    else if (a.content?.text !== b.content?.text) changes.push(`changed: ${key}`);
  }
  return changes;
}

export { isAppUrl, appChanges };

// Run only when executed directly (not imported).
if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const [oldPath, newPath] = process.argv.slice(2);
  if (!oldPath || !newPath) {
    console.error("Usage: node scripts/har-changed.mjs <old.har> <new.har>");
    process.exit(2);
  }
  const changes = appChanges(
    JSON.parse(readFileSync(oldPath, "utf8")),
    JSON.parse(readFileSync(newPath, "utf8"))
  );
  for (const change of changes) console.error(change);
  console.log(changes.length > 0);
}
