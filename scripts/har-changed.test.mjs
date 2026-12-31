import { describe, it } from "node:test";
import assert from "node:assert/strict";

import { appChanges, isAppUrl } from "./har-changed.mjs";

const SITE = "https://www.newrecruit.eu";

function entry(url, text, { status = 200, method = "GET", date = "Thu, 31 Dec 2026 04:30:00 GMT" } = {}) {
  return {
    startedDateTime: date,
    request: { method, url },
    response: { status, headers: [{ name: "date", value: date }], content: { text } },
  };
}

const har = (...entries) => ({ log: { entries } });

const page = entry(`${SITE}/app`, "<html>39.22</html>");
const script = entry(`${SITE}/_nuxt/CCizl642.js`, "code");

describe("isAppUrl", () => {
  it("takes the site's pages, scripts and assets", () => {
    for (const path of ["/", "/app", "/_nuxt/CCizl642.js", "/worker.js", "/assets/icons/force2.svg"]) {
      assert.ok(isAppUrl(SITE + path), path);
    }
  });

  it("leaves out the API, the websocket and other hosts", () => {
    for (const url of [
      `${SITE}/api/rpc?m=systems_get`,
      `${SITE}/api/library?ids=6`,
      `${SITE}/api/monitoring`,
      `${SITE}:8090/`,
      "https://fonts.googleapis.com/css?family=Archivo",
    ]) {
      assert.ok(!isAppUrl(url), url);
    }
  });
});

describe("appChanges", () => {
  it("sees no change in a second recording of the same site", () => {
    const later = { date: "Fri, 01 Jan 2027 04:30:00 GMT" };
    assert.deepEqual(
      appChanges(
        har(page, script),
        har(entry(`${SITE}/_nuxt/CCizl642.js`, "code", later), entry(`${SITE}/app`, "<html>39.22</html>", later))
      ),
      []
    );
  });

  it("ignores the community's game library", () => {
    const library = (text) => entry(`${SITE}/api/rpc?m=systems_get`, text, { method: "POST" });
    assert.deepEqual(appChanges(har(page, library("[1]")), har(page, library("[1,2]"))), []);
  });

  it("ignores a request the browser dropped, on either side", () => {
    const icon = entry(`${SITE}/assets/icons/force2.svg`, "<svg/>");
    const dropped = entry(`${SITE}/assets/icons/force2.svg`, undefined, { status: -1 });
    assert.deepEqual(appChanges(har(page, icon), har(page, dropped)), []);
    assert.deepEqual(appChanges(har(page, dropped), har(page, icon)), []);
    assert.deepEqual(appChanges(har(page), har(page, dropped)), []);
  });

  it("reports a page or script whose content changed", () => {
    assert.deepEqual(appChanges(har(page), har(entry(`${SITE}/app`, "<html>39.23</html>"))), [
      `changed: GET ${SITE}/app`,
    ]);
  });

  it("reports a file that came or went", () => {
    assert.deepEqual(appChanges(har(page), har(page, script)), [`added: GET ${SITE}/_nuxt/CCizl642.js`]);
    assert.deepEqual(appChanges(har(page, script), har(page)), [`removed: GET ${SITE}/_nuxt/CCizl642.js`]);
  });

  it("reports a changed status", () => {
    assert.deepEqual(appChanges(har(page), har(entry(`${SITE}/app`, "", { status: 404 }))), [
      `status 200 -> 404: GET ${SITE}/app`,
    ]);
  });

  // `false` would read as "NR is unchanged" about a recording that holds nothing of NR.
  it("refuses a HAR with no app in it", () => {
    assert.throws(() => appChanges(har(page), har()), /the new HAR has no response from the NR app/);
    assert.throws(() => appChanges(har(), har(page)), /the old HAR has no response from the NR app/);
  });
});
