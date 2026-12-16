import { describe, it } from "node:test";
import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { readFileSync } from "node:fs";

import {
  appImageSquashfsOffset,
  asarEntries,
  crc32,
  deterministicZip,
  mirrorNames,
  packageRelease,
  parseUpdateManifest,
  pinTestData,
  readAsarEntry,
  rendererFiles,
  Squashfs,
  upstreamRelease,
  verifyAgainstManifest,
} from "./nr-editor-mirror.mjs";
import { buildAsar, SAMPLE_BLOCK_SIZE, SAMPLE_VERSION, sampleAsarEntries, sampleTree } from "./fixtures/nr-editor-mirror/sample-tree.mjs";

// sample.squashfs is sampleTree() packed by mksquashfs (gzip, 4 KiB blocks); sample-tree.mjs says how.
const SQUASHFS = readFileSync(new URL("./fixtures/nr-editor-mirror/sample.squashfs", import.meta.url));
const TREE = sampleTree();

/** An ELF64 little-endian header whose section headers end at `offset`, followed by `payload` there. */
function fakeAppImage(payload, offset = 4096) {
  const elf = Buffer.alloc(offset);
  elf.writeUInt32BE(0x7f454c46, 0);
  elf[4] = 2; // 64-bit
  elf[5] = 1; // little-endian
  elf.writeBigUInt64LE(BigInt(offset - 64 * 3), 0x28); // e_shoff
  elf.writeUInt16LE(64, 0x3a); // e_shentsize
  elf.writeUInt16LE(3, 0x3c); // e_shnum
  return Buffer.concat([elf, payload]);
}

function manifestFor(name, bytes, version = SAMPLE_VERSION) {
  const sha512 = createHash("sha512").update(bytes).digest("base64");
  return [
    `version: ${version}`,
    "files:",
    `  - url: ${name}`,
    `    sha512: ${sha512}`,
    `    size: ${bytes.length}`,
    "    blockMapSize: 1234",
    `path: ${name}`,
    `sha512: ${sha512}`,
    "releaseDate: '2026-11-24T13:11:19.689Z'",
    "",
  ].join("\n");
}

/** Reads back a stored zip: name → { data, crc } from the central directory and local headers. */
function readZip(zip) {
  const end = zip.length - 22;
  assert.equal(zip.readUInt32LE(end), 0x06054b50);
  const count = zip.readUInt16LE(end + 10);
  let p = zip.readUInt32LE(end + 16);
  const out = new Map();
  for (let i = 0; i < count; i++) {
    assert.equal(zip.readUInt32LE(p), 0x02014b50);
    assert.equal(zip.readUInt16LE(p + 10), 0, "stored");
    const crc = zip.readUInt32LE(p + 16);
    const size = zip.readUInt32LE(p + 24);
    const nameLength = zip.readUInt16LE(p + 28);
    const local = zip.readUInt32LE(p + 42);
    const name = zip.toString("utf8", p + 46, p + 46 + nameLength);
    const dataStart = local + 30 + zip.readUInt16LE(local + 26) + zip.readUInt16LE(local + 28);
    out.set(name, { data: zip.subarray(dataStart, dataStart + size), crc });
    p += 46 + nameLength;
  }
  return out;
}

describe("mirrorNames", () => {
  it("spells the archive tag and asset from the version", () => {
    assert.deepEqual(mirrorNames("1.9.1"), { tag: "desktop-v1.9.1", asset: "nr-editor-desktop-1.9.1.zip" });
  });

  it("refuses anything that is not MAJOR.MINOR.PATCH, since it ends up in a tag and a file name", () => {
    for (const bad of ["v1.9.1", "1.9", "1.9.1-beta", "1.9.1; rm -rf /", ""]) {
      assert.throws(() => mirrorNames(bad), /not an editor version/, bad);
    }
  });
});

describe("the update manifest", () => {
  it("reads electron-builder's latest-linux.yml", () => {
    const m = parseUpdateManifest(manifestFor("NewRecruit-Editor-1.9.1.AppImage", Buffer.from("x"), "1.9.1"));
    assert.equal(m.version, "1.9.1");
    assert.equal(m.files.length, 1);
    assert.equal(m.files[0].url, "NewRecruit-Editor-1.9.1.AppImage");
    assert.equal(m.files[0].size, 1);
  });

  it("refuses a shape it does not understand rather than guessing", () => {
    assert.throws(() => parseUpdateManifest("version: 1.0.0\nfiles:\n- url: a\n"), /cannot read line/);
    assert.throws(() => parseUpdateManifest("files:\n  - url: a\n    sha512: b\n    size: 1\n"), /no version/);
    assert.throws(() => parseUpdateManifest("version: 1.0.0\nfiles:\n  - url: a\n    size: 1\n"), /lacks url, sha512 or size/);
  });

  it("accepts the package it lists, and nothing else", () => {
    const bytes = Buffer.from("the package");
    const m = parseUpdateManifest(manifestFor("p.AppImage", bytes));
    verifyAgainstManifest(bytes, "p.AppImage", m);
    assert.throws(() => verifyAgainstManifest(Buffer.from("the packagE"), "p.AppImage", m), /does not match the sha512/);
    assert.throws(() => verifyAgainstManifest(Buffer.from("short"), "p.AppImage", m), /bytes; the update manifest says/);
    assert.throws(() => verifyAgainstManifest(bytes, "other.AppImage", m), /lists no 'other.AppImage'/);
  });
});

describe("upstreamRelease", () => {
  const manifest = (version, ...urls) => ({ version, files: urls.map((url) => ({ url, sha512: "x", size: 1 })) });

  it("names the release's AppImage and the mirror it becomes", () => {
    assert.deepEqual(upstreamRelease(manifest("1.9.1", "NewRecruit-Editor-1.9.1.AppImage"), "v1.9.1"), {
      version: "1.9.1",
      appImage: "NewRecruit-Editor-1.9.1.AppImage",
      tag: "desktop-v1.9.1",
      asset: "nr-editor-desktop-1.9.1.zip",
    });
  });

  it("refuses a manifest that is not the release's own", () => {
    assert.throws(() => upstreamRelease(manifest("1.9.0", "a.AppImage"), "v1.9.1"), /tagged 'v1.9.1', but its update manifest publishes version 1.9.0/);
    assert.throws(() => upstreamRelease(manifest("1.9.1", "a.AppImage"), "1.9.1"), /tagged '1.9.1'/);
  });

  it("wants exactly one AppImage, under a name that is safe to download to", () => {
    assert.throws(() => upstreamRelease(manifest("1.9.1", "a.zip"), "v1.9.1"), /lists 0 AppImages/);
    assert.throws(() => upstreamRelease(manifest("1.9.1", "a.AppImage", "b.AppImage"), "v1.9.1"), /lists 2 AppImages/);
    assert.throws(() => upstreamRelease(manifest("1.9.1", "../a.AppImage"), "v1.9.1"), /not a plain file name/);
    assert.throws(() => upstreamRelease(manifest("1.9.1", "-a.AppImage"), "v1.9.1"), /not a plain file name/);
  });

  it("refuses a version that cannot become a tag", () => {
    assert.throws(() => upstreamRelease(manifest("1.9.1-beta", "a.AppImage"), "v1.9.1-beta"), /not an editor version/);
  });
});

describe("AppImage", () => {
  it("finds the squashfs image where the ELF section headers end", () => {
    assert.equal(appImageSquashfsOffset(fakeAppImage(SQUASHFS, 4096)), 4096);
    assert.equal(appImageSquashfsOffset(fakeAppImage(SQUASHFS, 512)), 512);
  });

  it("refuses a file that is not one", () => {
    assert.throws(() => appImageSquashfsOffset(SQUASHFS), /no ELF header/);
    assert.throws(() => appImageSquashfsOffset(fakeAppImage(Buffer.alloc(200))), /no squashfs image/);
  });
});

describe("squashfs", () => {
  const fs = new Squashfs(SQUASHFS);

  it("reads every regular file of the sample tree byte for byte", () => {
    for (const [path, expected] of Object.entries(TREE)) {
      if (!Buffer.isBuffer(expected)) continue;
      assert.deepEqual(fs.readFile(path), expected, path);
    }
  });

  it("covers the shapes the reader has to handle", () => {
    assert.equal(fs.blockSize, SAMPLE_BLOCK_SIZE);
    assert.equal(TREE["exact.bin"].length % SAMPLE_BLOCK_SIZE, 0, "whole blocks, no fragment");
    assert.ok(TREE["big.bin"].length > 3 * SAMPLE_BLOCK_SIZE && TREE["big.bin"].length % SAMPLE_BLOCK_SIZE !== 0, "blocks and a tail");
    assert.equal(fs.list("many").length, 400);
    assert.equal(fs.stat("many").extended, true, "a listing past one metadata block gets an extended inode");
    assert.equal(fs.stat("nested").extended, false);
    // mksquashfs puts a file smaller than a block into a fragment, and (without -always-use-fragments)
    // ends a larger one with a short last block instead.
    assert.notEqual(fs.stat("small.txt").fragment, 0xffffffff, "small.txt lives in a fragment");
    assert.notEqual(fs.stat("nested/deeper/leaf.txt").fragmentOffset, 0, "leaf.txt sits further into a fragment");
    assert.equal(fs.stat("big.bin").fragment, 0xffffffff);
    assert.equal(fs.stat("big.bin").blocks.length, Math.ceil(TREE["big.bin"].length / SAMPLE_BLOCK_SIZE), "a short last block");
    assert.ok(fs.stat("random.bin").blocks.some((b) => b & 0x1000000), "random.bin has a stored (uncompressed) block");
    assert.deepEqual(fs.list("nested/deeper"), ["leaf.txt"]);
    assert.deepEqual(fs.list("/").sort(), ["big.bin", "empty.txt", "exact.bin", "link.txt", "many", "nested", "random.bin", "resources", "small.txt"]);
  });

  it("reads the same image inside an AppImage", () => {
    const appImage = fakeAppImage(SQUASHFS);
    const inner = new Squashfs(appImage, appImageSquashfsOffset(appImage));
    assert.deepEqual(inner.readFile("resources/app.asar"), TREE["resources/app.asar"]);
  });

  it("refuses a symlink, a directory and a missing path instead of following or inventing them", () => {
    assert.throws(() => fs.readFile("link.txt"), /is a symlink, not a regular file/);
    assert.throws(() => fs.readFile("nested"), /is a dir, not a regular file/);
    assert.throws(() => fs.readFile("nested/missing.txt"), /'nested\/missing.txt' is not in the squashfs image/);
    assert.throws(() => fs.readFile("small.txt/x"), /is a file, not a directory/);
  });

  it("refuses a compression it cannot read, naming it", () => {
    const xz = Buffer.from(SQUASHFS);
    xz.writeUInt16LE(4, 20);
    assert.throws(() => new Squashfs(xz), /compression 4 — only gzip/);
  });

  it("refuses a truncated image", () => {
    assert.throws(() => new Squashfs(SQUASHFS.subarray(0, SQUASHFS.length / 2)), /truncated/);
  });
});

describe("asar", () => {
  it("lists files in path order and reads them, checking the recorded hashes", () => {
    const entries = sampleAsarEntries();
    const asar = buildAsar(entries);
    const listed = asarEntries(asar);
    assert.deepEqual(listed.map((e) => e.path), Object.keys(entries).sort((a, b) => Buffer.compare(Buffer.from(a), Buffer.from(b))));
    for (const e of listed) assert.deepEqual(readAsarEntry(asar, e), entries[e.path], e.path);
  });

  it("reads an archive without integrity hashes too", () => {
    const asar = buildAsar({ "a.txt": Buffer.from("a") }, { integrity: false });
    assert.deepEqual(readAsarEntry(asar, asarEntries(asar)[0]), Buffer.from("a"));
  });

  it("refuses a file whose bytes do not match its recorded hash", () => {
    const asar = buildAsar({ "a.txt": Buffer.from("abc") });
    const tampered = Buffer.from(asar);
    tampered[tampered.length - 1] ^= 1;
    assert.throws(() => readAsarEntry(tampered, asarEntries(tampered)[0]), /does not match the hash/);
  });

  it("refuses a name that could climb out of the folder it is extracted to", () => {
    const json = Buffer.from(JSON.stringify({ files: { "..": { files: { "x.txt": { size: 0, offset: "0" } } } } }));
    const asar = Buffer.alloc(16 + json.length);
    asar.writeUInt32LE(4, 0);
    asar.writeUInt32LE(8 + json.length, 4);
    asar.writeUInt32LE(4 + json.length, 8);
    asar.writeUInt32LE(json.length, 12);
    json.copy(asar, 16);
    assert.throws(() => asarEntries(asar), /not a plain file name/);
  });
});

describe("the renderer", () => {
  it("is the archive minus the Electron main process: its entry, the preload and node_modules", () => {
    const { version, files } = rendererFiles(buildAsar(sampleAsarEntries()));
    assert.equal(version, SAMPLE_VERSION);
    assert.deepEqual(files.map((f) => f.path), ["assets/icon.svg", "entry.js", "entry.js.map", "index.html", "package.json"]);
  });

  it("refuses an archive that is not the Nuxt app the drivers open", () => {
    const { "index.html": _, ...noIndex } = sampleAsarEntries();
    assert.throws(() => rendererFiles(buildAsar(noIndex)), /no index.html mounting #__nuxt/);
    const notNuxt = { ...sampleAsarEntries(), "index.html": Buffer.from("<html></html>") };
    assert.throws(() => rendererFiles(buildAsar(notNuxt)), /no index.html mounting #__nuxt/);
  });

  it("refuses a renderer file it would have to leave out: unpacked or a link", () => {
    const unpacked = { ...sampleAsarEntries(), "chunk.js": { data: Buffer.from("x"), unpacked: true } };
    assert.throws(() => rendererFiles(buildAsar(unpacked)), /'chunk.js' is unpacked outside the archive/);
    const linked = { ...sampleAsarEntries(), "chunk.js": { link: "entry.js" } };
    assert.throws(() => rendererFiles(buildAsar(linked)), /'chunk.js' is a link/);
  });

  it("ignores links and unpacked files among the main process's dependencies", () => {
    const entries = { ...sampleAsarEntries(), "node_modules/native/addon.node": { data: Buffer.from("x"), unpacked: true } };
    assert.equal(rendererFiles(buildAsar(entries)).files.length, 5);
  });
});

describe("deterministicZip", () => {
  const files = [
    { path: "index.html", data: Buffer.from("<div id=\"__nuxt\"></div>") },
    { path: "assets/é.svg", data: Buffer.from("<svg/>") },
    { path: "empty", data: Buffer.alloc(0) },
  ];

  it("gives the same bytes for the same files in any order", () => {
    assert.deepEqual(deterministicZip(files), deterministicZip([...files].reverse()));
  });

  it("round-trips names, bytes and checksums", () => {
    const read = readZip(deterministicZip(files));
    assert.deepEqual([...read.keys()], ["assets/é.svg", "empty", "index.html"]);
    for (const f of files) {
      assert.deepEqual(read.get(f.path).data, f.data);
      assert.equal(read.get(f.path).crc, crc32(f.data));
    }
  });

  it("computes the standard CRC-32", () => {
    assert.equal(crc32(Buffer.from("123456789")), 0xcbf43926);
    assert.equal(crc32(Buffer.alloc(0)), 0);
  });

  it("refuses the same path twice", () => {
    assert.throws(() => deterministicZip([files[0], files[0]]), /twice/);
  });
});

describe("packageRelease", () => {
  const appImage = fakeAppImage(SQUASHFS);
  const name = `NewRecruit-Editor-${SAMPLE_VERSION}.AppImage`;

  it("verifies the AppImage, unpacks its web app and names the mirror", () => {
    const result = packageRelease({ appImage, appImageName: name, manifestText: manifestFor(name, appImage) });
    assert.equal(result.version, SAMPLE_VERSION);
    assert.equal(result.tag, `desktop-v${SAMPLE_VERSION}`);
    assert.equal(result.asset, `nr-editor-desktop-${SAMPLE_VERSION}.zip`);
    assert.equal(result.files, 5);
    assert.deepEqual(result.source, { name, size: appImage.length, sha512: createHash("sha512").update(appImage).digest("base64") });
    assert.equal(result.sha256, createHash("sha256").update(result.zip).digest("hex"));
    assert.deepEqual([...readZip(result.zip).keys()], ["assets/icon.svg", "entry.js", "entry.js.map", "index.html", "package.json"]);
  });

  it("is reproducible: a rebuild is byte-identical", () => {
    const a = packageRelease({ appImage, appImageName: name, manifestText: manifestFor(name, appImage) });
    const b = packageRelease({ appImage: Buffer.from(appImage), appImageName: name, manifestText: manifestFor(name, appImage) });
    assert.equal(a.sha256, b.sha256);
  });

  it("refuses an AppImage its manifest does not vouch for, before reading anything from it", () => {
    const other = Buffer.from(appImage);
    other[other.length - 1] ^= 1;
    assert.throws(() => packageRelease({ appImage: other, appImageName: name, manifestText: manifestFor(name, appImage) }), /does not match the sha512/);
  });

  it("refuses an app whose version is not the one its manifest publishes", () => {
    assert.throws(
      () => packageRelease({ appImage, appImageName: name, manifestText: manifestFor(name, appImage, "9.9.9") }),
      /the app says it is 0.0.1; its update manifest says 9.9.9/,
    );
  });
});

describe("pinTestData", () => {
  const testdata = `${JSON.stringify({
    "newrecruit-har": { repo: "WarHub/newrecruit-har", tag: "v1", sha256: { "newrecruit.har": "a".repeat(64) } },
    "nr-editor": { repo: "WarHub/nr-editor-archive", tag: "gh-pages-d756d17e", pattern: "old.zip", assetSha256: { "old.zip": "b".repeat(64) } },
    "battlescribe-app": { repo: "WarHub/battlescribe-archive", tag: "v2", pattern: "*.zip", path: "lib/battlescribe" },
  }, null, 2)}\n`;

  it("points the nr-editor entry at the archive release and leaves the rest as it was", () => {
    const sha256 = "c".repeat(64);
    const out = JSON.parse(pinTestData(testdata, { tag: "desktop-v1.9.1", asset: "nr-editor-desktop-1.9.1.zip", sha256 }));
    assert.deepEqual(out["nr-editor"], {
      repo: "WarHub/nr-editor-archive",
      tag: "desktop-v1.9.1",
      pattern: "nr-editor-desktop-1.9.1.zip",
      assetSha256: { "nr-editor-desktop-1.9.1.zip": sha256 },
    });
    const before = JSON.parse(testdata);
    assert.deepEqual(out["newrecruit-har"], before["newrecruit-har"]);
    assert.deepEqual(out["battlescribe-app"], before["battlescribe-app"]);
    assert.deepEqual(Object.keys(out), Object.keys(before));
  });

  it("keeps the file's formatting: re-pinning the release already pinned changes no byte", () => {
    const pin = { tag: "desktop-v1.9.1", asset: "nr-editor-desktop-1.9.1.zip", sha256: "c".repeat(64) };
    const pinned = testdata.replace(
      /"nr-editor": \{[^}]*\{[^}]*\}\s*\}/,
      `"nr-editor": {\n    "repo": "WarHub/nr-editor-archive",\n    "tag": "${pin.tag}",\n    "pattern": "${pin.asset}",\n    "assetSha256": {\n      "${pin.asset}": "${pin.sha256}"\n    }\n  }`,
    );
    assert.notEqual(pinned, testdata, "the fixture's own pin was rewritten");
    assert.equal(pinTestData(pinned, pin), pinned);
  });

  it("writes testdata.json the way the checked-in file is formatted", () => {
    const real = readFileSync(new URL("../testdata.json", import.meta.url), "utf8");
    assert.equal(`${JSON.stringify(JSON.parse(real), null, 2)}\n`, real);
  });

  it("refuses a tag, asset or hash it did not name", () => {
    const sha256 = "c".repeat(64);
    assert.throws(() => pinTestData(testdata, { tag: "v1.9.1", asset: "nr-editor-desktop-1.9.1.zip", sha256 }), /not an archive tag/);
    assert.throws(() => pinTestData(testdata, { tag: "desktop-v1.9.1", asset: "other.zip", sha256 }), /not an archive tag/);
    assert.throws(() => pinTestData(testdata, { tag: "desktop-v1.9.1", asset: "nr-editor-desktop-1.9.1.zip", sha256: "C".repeat(64) }), /not a sha256/);
  });
});
