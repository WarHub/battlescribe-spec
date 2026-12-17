#!/usr/bin/env node

// sample-tree.mjs — the synthetic file tree inside sample.squashfs, the fixture
// nr-editor-mirror.test.mjs reads. One description serves both sides: the tests take their expected
// bytes from sampleTree(), and running this file writes the tree that sample.squashfs was built from.
// None of it comes from the NR Editor: the editor's files never enter this repository.
//
// Rebuilding the fixture (squashfs-tools 4.6, in any Linux container):
//   node scripts/fixtures/nr-editor-mirror/sample-tree.mjs <empty dir>
//   mksquashfs <dir> sample.squashfs -comp gzip -b 4096 -noappend -all-root \
//     -mkfs-time 0 -all-time 0 -no-xattrs -no-progress -quiet
//
// The tree covers each shape the reader handles: a file wholly in a fragment, an empty file, a file of
// whole blocks, a file of blocks plus a short last block, an incompressible (stored) block, nested
// directories, a directory listing long enough to need an extended inode, a symlink, and a small
// app.asar standing in for the one an Electron package carries.

import { createHash } from "node:crypto";
import { mkdirSync, symlinkSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { pathToFileURL } from "node:url";

/** The squashfs block size the fixture is built with (`-b 4096`), the smallest mksquashfs allows. */
export const SAMPLE_BLOCK_SIZE = 4096;

/** The version the sample app.asar's package.json declares. */
export const SAMPLE_VERSION = "0.0.1";

/** A deterministic, incompressible byte stream: xorshift32 from a fixed seed. */
function noise(length, seed) {
  const out = Buffer.alloc(length);
  let x = seed >>> 0;
  for (let i = 0; i < length; i++) {
    x ^= x << 13;
    x >>>= 0;
    x ^= x >>> 17;
    x ^= x << 5;
    x >>>= 0;
    out[i] = x & 0xff;
  }
  return out;
}

/**
 * Builds an asar archive the way Electron's packager lays one out: an 8-byte pickle holding the header
 * size, a pickle holding the JSON header, then each file's bytes at the offset the header records.
 * `entries` maps a path to a Buffer, or to `{ data, unpacked: true }` / `{ link: "target" }`.
 * `integrity: false` leaves the per-file hashes out, as older packagers did.
 */
export function buildAsar(entries, { integrity = true } = {}) {
  const root = { files: {} };
  const blobs = [];
  let offset = 0;
  for (const [path, value] of Object.entries(entries)) {
    const parts = path.split("/");
    let dir = root;
    for (const part of parts.slice(0, -1)) {
      dir.files[part] ??= { files: {} };
      dir = dir.files[part];
    }
    const name = parts.at(-1);
    if (value && value.link !== undefined) {
      dir.files[name] = { link: value.link };
      continue;
    }
    const data = Buffer.isBuffer(value) ? value : value.data;
    const node = { size: data.length };
    if (value.unpacked) {
      node.unpacked = true;
    } else {
      node.offset = String(offset);
      blobs.push(data);
      offset += data.length;
    }
    if (integrity) {
      const hash = createHash("sha256").update(data).digest("hex");
      node.integrity = { algorithm: "SHA256", hash, blockSize: 4194304, blocks: [hash] };
    }
    dir.files[name] = node;
  }
  const json = Buffer.from(JSON.stringify(root), "utf8");
  const padded = Math.ceil(json.length / 4) * 4;
  const header = Buffer.alloc(16 + padded);
  header.writeUInt32LE(4, 0); // size pickle: payload of 4 bytes
  header.writeUInt32LE(8 + padded, 4); // header pickle's total size
  header.writeUInt32LE(4 + padded, 8); // header pickle's payload size
  header.writeUInt32LE(json.length, 12); // the JSON string's length
  json.copy(header, 16);
  return Buffer.concat([header, ...blobs]);
}

/** The renderer files the sample app.asar holds, as an Electron build would lay them out. */
export function sampleAsarEntries() {
  return {
    "index.html": Buffer.from('<!DOCTYPE html><html><body><div id="__nuxt"></div></body></html>'),
    "entry.js": Buffer.from("console.log('renderer');\n"),
    "entry.js.map": Buffer.from('{"version":3,"sources":[]}'),
    "assets/icon.svg": Buffer.from("<svg/>"),
    "main.js": Buffer.from("require('electron');\n"),
    "preload.js": Buffer.from("require('electron').contextBridge;\n"),
    "package.json": Buffer.from(JSON.stringify({ name: "sample", version: SAMPLE_VERSION, main: "main.js" })),
    "node_modules/dep/index.js": Buffer.from("module.exports = 1;\n"),
  };
}

/**
 * The tree, as `{ path: Buffer | { link } }`. Paths use forward slashes; the order is irrelevant.
 */
export function sampleTree() {
  const tree = {
    "small.txt": Buffer.from("hello squashfs\n"),
    "empty.txt": Buffer.alloc(0),
    // Exactly two blocks: no fragment tail.
    "exact.bin": Buffer.from(Array.from({ length: 2 * SAMPLE_BLOCK_SIZE }, (_, i) => (i * 7) % 251)),
    // Several compressible blocks and a short last one.
    "big.bin": Buffer.from(Array.from({ length: 400 }, (_, i) => `line ${String(i).padStart(5, "0")} of a compressible file\n`).join("")),
    // Incompressible: mksquashfs stores the block as is and flags it so.
    "random.bin": noise(SAMPLE_BLOCK_SIZE + 904, 20261217),
    "nested/deeper/leaf.txt": Buffer.from("leaf\n"),
    "link.txt": { link: "small.txt" },
    "resources/app.asar": buildAsar(sampleAsarEntries()),
  };
  for (let i = 0; i < 400; i++) {
    const n = String(i).padStart(3, "0");
    tree[`many/file-${n}-with-a-long-name-so-the-listing-spans-metadata-blocks.txt`] = Buffer.from(`${i}\n`);
  }
  return tree;
}

/** Writes sampleTree() under `root`. */
export function writeSampleTree(root) {
  for (const [path, value] of Object.entries(sampleTree())) {
    const target = join(root, ...path.split("/"));
    mkdirSync(dirname(target), { recursive: true });
    if (Buffer.isBuffer(value)) {
      writeFileSync(target, value);
    } else {
      symlinkSync(value.link, target);
    }
  }
}

const isMain = process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href;
if (isMain) {
  const root = process.argv[2];
  if (!root) {
    console.error("usage: node sample-tree.mjs <empty directory>");
    process.exit(2);
  }
  writeSampleTree(root);
}
