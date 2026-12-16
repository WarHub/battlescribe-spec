#!/usr/bin/env node

// nr-editor-mirror.mjs — turn a NewRecruit Editor desktop release into the static web app the frozen
// NR Editor lanes serve, without running anything from it.
//
// The editor ships only as an Electron app (github.com/NewRecruit-eu/nr-editor/releases). Its
// resources/app.asar holds the same Nuxt/Pinia web app the drivers were written against, generated for
// Electron; every native feature is reached at run time through a `window.electron` bridge the
// Electron shell injects, so in a plain browser the app takes its web code paths. This script unpacks
// that web app from the Linux AppImage — squashfs, then asar, both read here in plain Node — and packs
// it as a zip whose bytes depend only on the release: the same release always gives the same zip, so
// a mirror can be checked by rebuilding it.
//
// The editor carries no licence: the zip goes to the private WarHub/nr-editor-archive, never to this
// repository, its logs or its artifacts. This script prints names, counts and hashes, never content.
//
// Usage:
//   node scripts/nr-editor-mirror.mjs upstream --manifest <latest-linux.yml> --release-tag <tag>
//       Which file of an upstream release to fetch, and the mirror it becomes, as JSON:
//       { version, appImage, tag, asset }. Refuses a manifest that is not that release's own.
//   node scripts/nr-editor-mirror.mjs package --appimage <file> --manifest <latest-linux.yml> --out <zip>
//       Check the AppImage against the update manifest published beside it, unpack its web app, write
//       the zip, and print { version, tag, asset, sha256, files, bytes, source } as JSON, source being
//       the AppImage as the manifest vouches for it: { name, size, sha512 }.
//   node scripts/nr-editor-mirror.mjs pin --tag <tag> --asset <name> --sha256 <hex> [--testdata <file>]
//       Point testdata.json's "nr-editor" entry at that archive release.

import { createHash } from "node:crypto";
import { readFileSync, writeFileSync } from "node:fs";
import { basename } from "node:path";
import { pathToFileURL } from "node:url";
import { inflateSync } from "node:zlib";

/** Where mirrored editor versions live. Private: the editor has no licence. */
export const ARCHIVE_REPO = "WarHub/nr-editor-archive";

const VERSION_PATTERN = /^\d+\.\d+\.\d+$/;

/** The archive release tag and asset name for an editor version — the one place they are spelled. */
export function mirrorNames(version) {
  if (!VERSION_PATTERN.test(version)) {
    throw new Error(`'${version}' is not an editor version (expected MAJOR.MINOR.PATCH)`);
  }
  return { tag: `desktop-v${version}`, asset: `nr-editor-desktop-${version}.zip` };
}

// ---------------------------------------------------------------------------------------------------
// The update manifest electron-builder publishes beside each package (latest-linux.yml)
// ---------------------------------------------------------------------------------------------------

/**
 * Reads electron-builder's update manifest: `version`, and `files`, each `{ url, sha512, size }`.
 * Only that flat shape is understood; a manifest it cannot read in full is an error, not a guess.
 */
export function parseUpdateManifest(text) {
  const manifest = { version: undefined, files: [] };
  let inFiles = false;
  let current;
  const scalar = (raw) => raw.trim().replace(/^'(.*)'$/, "$1").replace(/^"(.*)"$/, "$1");
  for (const line of text.split(/\r?\n/)) {
    if (line.trim() === "") continue;
    const item = /^\s+-\s+([A-Za-z0-9]+):\s*(.*)$/.exec(line);
    const nested = /^\s+([A-Za-z0-9]+):\s*(.*)$/.exec(line);
    const top = /^([A-Za-z0-9]+):\s*(.*)$/.exec(line);
    if (top) {
      inFiles = top[1] === "files";
      if (top[1] === "version") manifest.version = scalar(top[2]);
    } else if (inFiles && item) {
      current = { [item[1]]: scalar(item[2]) };
      manifest.files.push(current);
    } else if (inFiles && nested && current) {
      current[nested[1]] = scalar(nested[2]);
    } else {
      throw new Error(`update manifest: cannot read line '${line}'`);
    }
  }
  if (!manifest.version) throw new Error("update manifest: no version");
  for (const f of manifest.files) {
    if (!f.url || !f.sha512 || !/^\d+$/.test(f.size ?? "")) {
      throw new Error(`update manifest: file entry ${JSON.stringify(f)} lacks url, sha512 or size`);
    }
    f.size = Number(f.size);
  }
  return manifest;
}

/**
 * Throws unless `bytes`, published as `name`, is the file the manifest lists under that name; returns
 * that entry (`{ url, sha512, size }`).
 */
export function verifyAgainstManifest(bytes, name, manifest) {
  const entry = manifest.files.find((f) => f.url === name);
  if (!entry) {
    throw new Error(`the update manifest lists no '${name}' (it lists: ${manifest.files.map((f) => f.url).join(", ")})`);
  }
  if (bytes.length !== entry.size) {
    throw new Error(`'${name}' is ${bytes.length} bytes; the update manifest says ${entry.size}`);
  }
  const sha512 = createHash("sha512").update(bytes).digest("base64");
  if (sha512 !== entry.sha512) {
    throw new Error(`'${name}' does not match the sha512 its update manifest publishes (got ${sha512})`);
  }
  return entry;
}

const APPIMAGE_NAME = /^[A-Za-z0-9][A-Za-z0-9._-]*\.AppImage$/;

/**
 * The Linux AppImage of the upstream release tagged `releaseTag`, as its update manifest names it, and
 * the archive release it becomes. Throws unless the manifest is that release's own (it publishes the
 * version the tag names) and lists exactly one AppImage, under a plain file name.
 */
export function upstreamRelease(manifest, releaseTag) {
  if (releaseTag !== `v${manifest.version}`) {
    throw new Error(`the release is tagged '${releaseTag}', but its update manifest publishes version ${manifest.version}`);
  }
  const images = manifest.files.filter((f) => f.url.endsWith(".AppImage"));
  if (images.length !== 1) {
    throw new Error(`the update manifest lists ${images.length} AppImages; expected one`);
  }
  const appImage = images[0].url;
  if (!APPIMAGE_NAME.test(appImage)) throw new Error(`'${appImage}' is not a plain file name`);
  return { version: manifest.version, appImage, ...mirrorNames(manifest.version) };
}

// ---------------------------------------------------------------------------------------------------
// AppImage: an ELF runtime with a squashfs image appended at the end of its section headers
// ---------------------------------------------------------------------------------------------------

/** The byte offset of the squashfs image inside an AppImage (type 2): where the ELF ends. */
export function appImageSquashfsOffset(buf) {
  if (buf.length < 64 || buf.readUInt32BE(0) !== 0x7f454c46) throw new Error("not an AppImage: no ELF header");
  const is64 = buf[4] === 2;
  const le = buf[5] === 1;
  if (buf[4] !== 1 && buf[4] !== 2) throw new Error(`not an AppImage: ELF class ${buf[4]}`);
  const u16 = (o) => (le ? buf.readUInt16LE(o) : buf.readUInt16BE(o));
  const u32 = (o) => (le ? buf.readUInt32LE(o) : buf.readUInt32BE(o));
  const u64 = (o) => Number(le ? buf.readBigUInt64LE(o) : buf.readBigUInt64BE(o));
  const shoff = is64 ? u64(0x28) : u32(0x20);
  const shentsize = is64 ? u16(0x3a) : u16(0x2e);
  const shnum = is64 ? u16(0x3c) : u16(0x30);
  const offset = shoff + shentsize * shnum;
  if (offset + 4 > buf.length || buf.readUInt32LE(offset) !== SQUASHFS_MAGIC) {
    throw new Error(`not an AppImage: no squashfs image where its ELF ends (byte ${offset})`);
  }
  return offset;
}

// ---------------------------------------------------------------------------------------------------
// squashfs 4.0, read-only, gzip-compressed — what electron-builder's AppImages use
// ---------------------------------------------------------------------------------------------------

const SQUASHFS_MAGIC = 0x73717368; // "hsqs"
const COMPRESSION_GZIP = 1;
const METADATA_SIZE = 8192;
const NO_FRAGMENT = 0xffffffff;
const BLOCK_STORED = 0x1000000;
const INODE = { dir: 1, file: 2, symlink: 3, extDir: 8, extFile: 9, extSymlink: 10 };

/** A squashfs image starting at `base` in `buf`: `readFile(path)` and `list(path)`. */
export class Squashfs {
  constructor(buf, base = 0) {
    this.buf = buf;
    this.base = base;
    const sb = buf.subarray(base, base + 96);
    if (sb.length < 96 || sb.readUInt32LE(0) !== SQUASHFS_MAGIC) throw new Error("not a squashfs image");
    const major = sb.readUInt16LE(28);
    const minor = sb.readUInt16LE(30);
    if (major !== 4 || minor !== 0) throw new Error(`squashfs ${major}.${minor} — only 4.0 is read here`);
    const compression = sb.readUInt16LE(20);
    if (compression !== COMPRESSION_GZIP) {
      throw new Error(`squashfs compression ${compression} — only gzip (1) is read here; teach nr-editor-mirror.mjs the new one`);
    }
    this.blockSize = sb.readUInt32LE(12);
    if (1 << sb.readUInt16LE(22) !== this.blockSize) throw new Error("squashfs superblock: block size and block log disagree");
    this.fragmentCount = sb.readUInt32LE(16);
    this.rootInode = this.#u64(sb, 32);
    this.bytesUsed = this.#u64(sb, 40);
    this.inodeTable = this.#u64(sb, 64);
    this.directoryTable = this.#u64(sb, 72);
    this.fragmentTable = this.#u64(sb, 80);
    if (base + this.bytesUsed > buf.length) throw new Error("squashfs image is truncated");
  }

  #u64(b, o) {
    const v = b.readBigUInt64LE(o);
    if (v > BigInt(Number.MAX_SAFE_INTEGER)) throw new Error("squashfs offset out of range");
    return Number(v);
  }

  /** `length` bytes of the image at `pos` (relative to the image), bounds-checked. */
  #slice(pos, length) {
    if (pos < 0 || pos + length > this.bytesUsed) throw new Error(`squashfs read outside the image (byte ${pos})`);
    return this.buf.subarray(this.base + pos, this.base + pos + length);
  }

  /** One metadata block at `pos`: its data, and where the next one starts. */
  readMetadataBlock(pos) {
    const header = this.#slice(pos, 2).readUInt16LE(0);
    const size = header & 0x7fff;
    const raw = this.#slice(pos + 2, size);
    const data = header & 0x8000 ? raw : inflateSync(raw);
    if (data.length > METADATA_SIZE) throw new Error("squashfs metadata block larger than 8 KiB");
    return { data, next: pos + 2 + size };
  }

  #reader(tableStart, block, offset) {
    return new MetadataReader(this, tableStart + block, offset);
  }

  /** Decodes the inode a reference names (upper bits: metadata block, lower 16: offset in it). */
  readInode(ref) {
    const r = this.#reader(this.inodeTable, Math.floor(ref / 65536), ref % 65536);
    const type = r.u16();
    r.skip(14); // permissions, uid, gid, mtime, inode number
    switch (type) {
      case INODE.dir: {
        const blockIndex = r.u32();
        r.skip(4); // link count
        const fileSize = r.u16();
        const blockOffset = r.u16();
        return { kind: "dir", extended: false, blockIndex, blockOffset, listing: fileSize - 3 };
      }
      case INODE.extDir: {
        r.skip(4); // link count
        const fileSize = r.u32();
        const blockIndex = r.u32();
        r.skip(4 + 2); // parent inode, index count
        const blockOffset = r.u16();
        return { kind: "dir", extended: true, blockIndex, blockOffset, listing: fileSize - 3 };
      }
      case INODE.file:
      case INODE.extFile: {
        const ext = type === INODE.extFile;
        const blocksStart = ext ? r.u64() : r.u32();
        let size;
        if (ext) {
          size = r.u64();
          r.skip(8 + 4); // sparse bytes, link count
        }
        const fragment = r.u32();
        const fragmentOffset = r.u32();
        if (!ext) size = r.u32();
        else r.skip(4); // xattr index
        const count = fragment === NO_FRAGMENT ? Math.ceil(size / this.blockSize) : Math.floor(size / this.blockSize);
        const blocks = Array.from({ length: count }, () => r.u32());
        return { kind: "file", extended: ext, blocksStart, size, fragment, fragmentOffset, blocks };
      }
      case INODE.symlink:
      case INODE.extSymlink:
        return { kind: "symlink" };
      default:
        return { kind: `inode type ${type}` };
    }
  }

  /** A directory inode's entries: name → inode reference. */
  readDirectory(inode) {
    const entries = new Map();
    if (inode.listing <= 0) return entries;
    const r = this.#reader(this.directoryTable, inode.blockIndex, inode.blockOffset);
    let remaining = inode.listing;
    while (remaining > 0) {
      const count = r.u32() + 1;
      const start = r.u32();
      r.skip(4); // inode number base
      remaining -= 12;
      if (count > 256) throw new Error("squashfs directory header claims more than 256 entries");
      for (let i = 0; i < count; i++) {
        const offset = r.u16();
        r.skip(2 + 2); // inode number delta, type
        const nameSize = r.u16() + 1;
        const name = r.bytes(nameSize).toString("utf8");
        remaining -= 8 + nameSize;
        entries.set(name, start * 65536 + offset);
      }
    }
    if (remaining !== 0) throw new Error("squashfs directory listing overran its size");
    return entries;
  }

  /** The decoded inode at `path` (`kind`, `extended`, and the fields its kind carries). */
  stat(path) {
    return this.#lookup(path);
  }

  #lookup(path) {
    let inode = this.readInode(this.rootInode);
    const parts = path.split("/").filter((p) => p !== "");
    for (const [i, part] of parts.entries()) {
      if (inode.kind !== "dir") throw new Error(`'${parts.slice(0, i).join("/")}' in the squashfs image is a ${inode.kind}, not a directory`);
      const ref = this.readDirectory(inode).get(part);
      if (ref === undefined) throw new Error(`'${parts.slice(0, i + 1).join("/")}' is not in the squashfs image`);
      inode = this.readInode(ref);
    }
    return inode;
  }

  /** The names in the directory at `path`. */
  list(path) {
    const inode = this.#lookup(path);
    if (inode.kind !== "dir") throw new Error(`'${path}' in the squashfs image is a ${inode.kind}, not a directory`);
    return [...this.readDirectory(inode).keys()];
  }

  /** The bytes of the regular file at `path`. A symlink is refused, not followed. */
  readFile(path) {
    const inode = this.#lookup(path);
    if (inode.kind !== "file") throw new Error(`'${path}' in the squashfs image is a ${inode.kind}, not a regular file`);
    const out = Buffer.alloc(inode.size);
    let pos = inode.blocksStart;
    let written = 0;
    for (const entry of inode.blocks) {
      const onDisk = entry & 0xffffff;
      const want = Math.min(this.blockSize, inode.size - written);
      if (onDisk !== 0) {
        const raw = this.#slice(pos, onDisk);
        pos += onDisk;
        const data = entry & BLOCK_STORED ? raw : inflateSync(raw);
        if (data.length !== want) throw new Error(`'${path}': a data block holds ${data.length} bytes, expected ${want}`);
        data.copy(out, written);
      } // else a sparse block: zeros, which Buffer.alloc already wrote
      written += want;
    }
    if (inode.fragment !== NO_FRAGMENT) {
      const tail = inode.size - written;
      const fragment = this.#fragment(inode.fragment);
      if (inode.fragmentOffset + tail > fragment.length) throw new Error(`'${path}': its tail runs past its fragment`);
      fragment.copy(out, written, inode.fragmentOffset, inode.fragmentOffset + tail);
      written += tail;
    }
    if (written !== inode.size) throw new Error(`'${path}': read ${written} of ${inode.size} bytes`);
    return out;
  }

  #fragment(index) {
    if (index >= this.fragmentCount) throw new Error(`squashfs fragment ${index} of ${this.fragmentCount}`);
    const pointer = this.#u64(this.#slice(this.fragmentTable + 8 * Math.floor(index / 512), 8), 0);
    const r = new MetadataReader(this, pointer, (index % 512) * 16);
    const start = r.u64();
    const entry = r.u32();
    const raw = this.#slice(start, entry & 0xffffff);
    return entry & BLOCK_STORED ? raw : inflateSync(raw);
  }
}

/** Reads a run of squashfs metadata that may cross block boundaries. */
class MetadataReader {
  constructor(fs, pos, offset) {
    this.fs = fs;
    this.pos = pos;
    this.offset = offset;
    this.data = Buffer.alloc(0);
  }

  bytes(n) {
    while (this.data.length - this.offset < n) {
      const { data, next } = this.fs.readMetadataBlock(this.pos);
      if (data.length === 0) throw new Error("squashfs metadata ends early");
      this.data = Buffer.concat([this.data, data]);
      this.pos = next;
    }
    const out = this.data.subarray(this.offset, this.offset + n);
    this.offset += n;
    return out;
  }

  skip(n) {
    this.bytes(n);
  }

  u16() {
    return this.bytes(2).readUInt16LE(0);
  }

  u32() {
    return this.bytes(4).readUInt32LE(0);
  }

  u64() {
    const v = this.bytes(8).readBigUInt64LE(0);
    if (v > BigInt(Number.MAX_SAFE_INTEGER)) throw new Error("squashfs value out of range");
    return Number(v);
  }
}

// ---------------------------------------------------------------------------------------------------
// asar: Electron's archive — a pickled JSON header, then the files' bytes
// ---------------------------------------------------------------------------------------------------

/** Every file in an asar archive, as `{ path, size, offset, unpacked, link, integrity }`, in path order. */
export function asarEntries(buf) {
  if (buf.length < 16 || buf.readUInt32LE(0) !== 4) throw new Error("not an asar archive");
  const headerSize = buf.readUInt32LE(4);
  const jsonLength = buf.readUInt32LE(12);
  if (16 + jsonLength > 8 + headerSize || 8 + headerSize > buf.length) throw new Error("asar header runs past the archive");
  const header = JSON.parse(buf.toString("utf8", 16, 16 + jsonLength));
  const dataStart = 8 + headerSize;
  const out = [];
  const walk = (node, prefix) => {
    for (const [name, child] of Object.entries(node.files ?? {})) {
      if (name === "" || name === "." || name === ".." || /[/\\]/.test(name)) {
        throw new Error(`asar entry '${prefix}${name}' is not a plain file name`);
      }
      const path = prefix + name;
      if (child.files) {
        walk(child, `${path}/`);
      } else {
        out.push({
          path,
          size: child.size,
          offset: child.offset === undefined ? undefined : dataStart + Number(child.offset),
          unpacked: child.unpacked === true,
          link: child.link,
          integrity: child.integrity,
        });
      }
    }
  };
  walk(header, "");
  return out.sort((a, b) => compareBytes(a.path, b.path));
}

/** The bytes of one asar entry, checked against the hash the archive records for it. */
export function readAsarEntry(buf, entry) {
  if (entry.offset === undefined || !Number.isSafeInteger(entry.size) || entry.offset + entry.size > buf.length) {
    throw new Error(`asar entry '${entry.path}' lies outside the archive`);
  }
  const data = buf.subarray(entry.offset, entry.offset + entry.size);
  if (entry.integrity) {
    if (entry.integrity.algorithm !== "SHA256") throw new Error(`asar entry '${entry.path}': integrity algorithm ${entry.integrity.algorithm}`);
    const hash = createHash("sha256").update(data).digest("hex");
    if (hash !== entry.integrity.hash) throw new Error(`asar entry '${entry.path}' does not match the hash its archive records`);
  }
  return data;
}

/**
 * The web app inside an Electron app.asar: every file except the Electron main process — its
 * dependencies (node_modules/), its entry (package.json's "main") and the preload script. Fails if
 * what remains is not a Nuxt app the drivers can open, or if part of it is a link or lives outside
 * the archive (app.asar.unpacked), which this mirror does not carry.
 */
export function rendererFiles(asarBuf) {
  const entries = asarEntries(asarBuf);
  const pkgEntry = entries.find((e) => e.path === "package.json");
  if (!pkgEntry) throw new Error("app.asar has no package.json");
  const pkg = JSON.parse(readAsarEntry(asarBuf, pkgEntry).toString("utf8"));
  const mainProcess = new Set([pkg.main ?? "main.js", "preload.js"]);
  const files = [];
  for (const entry of entries) {
    if (entry.path.startsWith("node_modules/") || mainProcess.has(entry.path)) continue;
    if (entry.link !== undefined) throw new Error(`app.asar: '${entry.path}' is a link`);
    if (entry.unpacked) throw new Error(`app.asar: '${entry.path}' is unpacked outside the archive`);
    files.push({ path: entry.path, data: readAsarEntry(asarBuf, entry) });
  }
  const index = files.find((f) => f.path === "index.html");
  if (!index || !index.data.toString("utf8").includes('id="__nuxt"')) {
    throw new Error("app.asar: no index.html mounting #__nuxt — not the Nuxt app the NR Editor drivers open");
  }
  return { version: pkg.version, files };
}

// ---------------------------------------------------------------------------------------------------
// A zip whose bytes depend only on its files: stored (no compression), sorted, fixed timestamps
// ---------------------------------------------------------------------------------------------------

const CRC_TABLE = Array.from({ length: 256 }, (_, n) => {
  let c = n;
  for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
  return c >>> 0;
});

export function crc32(data) {
  let c = 0xffffffff;
  for (const byte of data) c = CRC_TABLE[(c ^ byte) & 0xff] ^ (c >>> 8);
  return (c ^ 0xffffffff) >>> 0;
}

function compareBytes(a, b) {
  return Buffer.compare(Buffer.from(a, "utf8"), Buffer.from(b, "utf8"));
}

/**
 * A zip of `files` (`{ path, data }`): entries sorted by path, stored rather than deflated (deflate
 * output varies between zlib builds; stored bytes do not), every timestamp 1980-01-01, no extra fields.
 */
export function deterministicZip(files) {
  const sorted = [...files].sort((a, b) => compareBytes(a.path, b.path));
  if (sorted.length > 0xffff) throw new Error("too many files for a zip without zip64");
  const DOS_DATE = (0 << 9) | (1 << 5) | 1; // 1980-01-01
  const UTF8 = 0x0800;
  const locals = [];
  const centrals = [];
  let offset = 0;
  let previous;
  for (const { path, data } of sorted) {
    if (path === previous) throw new Error(`'${path}' twice`);
    previous = path;
    const name = Buffer.from(path, "utf8");
    const crc = crc32(data);
    const local = Buffer.alloc(30);
    local.writeUInt32LE(0x04034b50, 0);
    local.writeUInt16LE(10, 4); // version needed: stored
    local.writeUInt16LE(UTF8, 6);
    local.writeUInt16LE(0, 8); // method: stored
    local.writeUInt16LE(0, 10); // time 00:00
    local.writeUInt16LE(DOS_DATE, 12);
    local.writeUInt32LE(crc, 14);
    local.writeUInt32LE(data.length, 18);
    local.writeUInt32LE(data.length, 22);
    local.writeUInt16LE(name.length, 26);
    local.writeUInt16LE(0, 28);
    const central = Buffer.alloc(46);
    central.writeUInt32LE(0x02014b50, 0);
    central.writeUInt16LE(20, 4); // made by: MS-DOS, 2.0
    central.writeUInt16LE(10, 6);
    central.writeUInt16LE(UTF8, 8);
    central.writeUInt16LE(0, 10);
    central.writeUInt16LE(0, 12);
    central.writeUInt16LE(DOS_DATE, 14);
    central.writeUInt32LE(crc, 16);
    central.writeUInt32LE(data.length, 20);
    central.writeUInt32LE(data.length, 24);
    central.writeUInt16LE(name.length, 28);
    central.writeUInt32LE(offset, 42); // comment, disk, attributes: zero
    locals.push(local, name, data);
    centrals.push(central, name);
    offset += 30 + name.length + data.length;
    if (offset > 0xffffffff) throw new Error("zip too large without zip64");
  }
  const cdSize = centrals.reduce((n, b) => n + b.length, 0);
  const end = Buffer.alloc(22);
  end.writeUInt32LE(0x06054b50, 0);
  end.writeUInt16LE(sorted.length, 8);
  end.writeUInt16LE(sorted.length, 10);
  end.writeUInt32LE(cdSize, 12);
  end.writeUInt32LE(offset, 16);
  return Buffer.concat([...locals, ...centrals, end]);
}

// ---------------------------------------------------------------------------------------------------
// The commands
// ---------------------------------------------------------------------------------------------------

/**
 * From an AppImage and its update manifest to the mirror zip: verify, unpack, pack. The AppImage is
 * read, never run.
 */
export function packageRelease({ appImage, appImageName, manifestText }) {
  const manifest = parseUpdateManifest(manifestText);
  const source = verifyAgainstManifest(appImage, appImageName, manifest);
  const fs = new Squashfs(appImage, appImageSquashfsOffset(appImage));
  const { version, files } = rendererFiles(fs.readFile("resources/app.asar"));
  if (version !== manifest.version) {
    throw new Error(`the app says it is ${version}; its update manifest says ${manifest.version}`);
  }
  const zip = deterministicZip(files);
  return {
    version,
    ...mirrorNames(version),
    sha256: createHash("sha256").update(zip).digest("hex"),
    files: files.length,
    bytes: files.reduce((n, f) => n + f.data.length, 0),
    source: { name: source.url, size: source.size, sha512: source.sha512 },
    zip,
  };
}

/** testdata.json with its "nr-editor" entry pointed at one archive release. Other entries are untouched. */
export function pinTestData(text, { tag, asset, sha256 }) {
  const version = /^desktop-v(.+)$/.exec(tag)?.[1];
  const names = version && mirrorNames(version);
  if (!names || names.tag !== tag || names.asset !== asset) {
    throw new Error(`'${tag}' / '${asset}' are not an archive tag and asset this script names`);
  }
  if (!/^[0-9a-f]{64}$/.test(sha256)) throw new Error(`'${sha256}' is not a sha256`);
  const data = JSON.parse(text);
  if (!data["nr-editor"]) throw new Error("testdata.json has no \"nr-editor\" entry");
  data["nr-editor"] = { repo: ARCHIVE_REPO, tag, pattern: asset, assetSha256: { [asset]: sha256 } };
  return `${JSON.stringify(data, null, 2)}\n`;
}

function parseArgs(argv) {
  const args = {};
  for (let i = 0; i < argv.length; i += 2) {
    if (!argv[i].startsWith("--") || argv[i + 1] === undefined) throw new Error(`unexpected argument '${argv[i]}'`);
    args[argv[i].slice(2)] = argv[i + 1];
  }
  return args;
}

function need(args, ...names) {
  for (const n of names) if (!args[n]) throw new Error(`--${n} is required`);
}

function main(argv) {
  const [command, ...rest] = argv;
  switch (command) {
    case "upstream": {
      const args = parseArgs(rest);
      need(args, "manifest", "release-tag");
      console.log(JSON.stringify(upstreamRelease(parseUpdateManifest(readFileSync(args.manifest, "utf8")), args["release-tag"])));
      return;
    }
    case "package": {
      const args = parseArgs(rest);
      need(args, "appimage", "manifest", "out");
      const result = packageRelease({
        appImage: readFileSync(args.appimage),
        appImageName: basename(args.appimage),
        manifestText: readFileSync(args.manifest, "utf8"),
      });
      writeFileSync(args.out, result.zip);
      const { zip, ...summary } = result;
      console.log(JSON.stringify(summary));
      return;
    }
    case "pin": {
      const args = parseArgs(rest);
      need(args, "tag", "asset", "sha256");
      const file = args.testdata ?? "testdata.json";
      writeFileSync(file, pinTestData(readFileSync(file, "utf8"), args));
      return;
    }
    default:
      throw new Error("usage: nr-editor-mirror.mjs upstream --manifest <yml> --release-tag <tag> | package --appimage <file> --manifest <yml> --out <zip> | pin --tag <tag> --asset <name> --sha256 <hex> [--testdata <file>]");
  }
}

const isMain = process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href;
if (isMain) {
  try {
    main(process.argv.slice(2));
  } catch (e) {
    console.error(`nr-editor-mirror: ${e.message}`);
    process.exit(1);
  }
}
