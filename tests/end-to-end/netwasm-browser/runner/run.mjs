// SPDX-License-Identifier: MIT
// Spike runner: serves a published NetWasm page and runs it in Chromium, Firefox and WebKit.
//
//   node run.mjs --dir <publish dir> [--page index.html] [--browsers chromium,firefox,webkit]
//                [--timeout 60000] [--actions actions.mjs] [--routes routes.mjs]
//                [--out result.json] [--allow-console-errors] [--ignore-console <regex>] [--headed] [--expect-ok]
//
// Without --actions, the page must set `window.__spike` to a JSON-serialisable result when it is done.
// With --actions, the module's default export `async (page, ctx) => result` drives the page itself.
// --routes names a module whose default export `(req, res, url) => boolean` may answer a request first.
// A console error or uncaught page error fails the run unless --allow-console-errors is given.
// --ignore-console skips console errors matching a regular expression (errors a test causes on purpose).
// With --expect-ok, the run also fails unless the result has ok === true.

import { createServer } from "node:http";
import { readFile, stat, writeFile, mkdir } from "node:fs/promises";
import { extname, resolve, dirname, join, normalize } from "node:path";
import { pathToFileURL } from "node:url";
import { chromium, firefox, webkit } from "playwright";

const args = parseArgs(process.argv.slice(2));
if (!args.dir) {
  console.error("usage: node run.mjs --dir <publish dir> [options]");
  process.exit(2);
}

const root = resolve(args.dir);
const page = args.page ?? "index.html";
const timeout = Number(args.timeout ?? 60000);
const engines = { chromium, firefox, webkit };
const browsers = (args.browsers ?? "chromium,firefox,webkit").split(",").map(s => s.trim()).filter(Boolean);
const actions = args.actions ? (await import(pathToFileURL(resolve(args.actions)).href)).default : null;
const routes = args.routes ? (await import(pathToFileURL(resolve(args.routes)).href)).default : null;
const ignoreConsole = typeof args["ignore-console"] === "string" ? new RegExp(args["ignore-console"]) : null;

const types = {
  ".html": "text/html; charset=utf-8", ".mjs": "text/javascript", ".js": "text/javascript",
  ".wasm": "application/wasm", ".json": "application/json", ".css": "text/css",
  ".txt": "text/plain; charset=utf-8", ".bin": "application/octet-stream",
};

const server = createServer(async (req, res) => {
  const url = new URL(req.url, "http://localhost");
  try {
    if (routes && (await routes(req, res, url))) return;
    let path = normalize(decodeURIComponent(url.pathname)).replace(/^([/\\])+/, "");
    if (path === "") path = page;
    const file = join(root, path);
    if (!file.startsWith(root)) { res.writeHead(403).end(); return; }
    const info = await stat(file).catch(() => null);
    if (!info || !info.isFile()) { res.writeHead(404).end(); return; }
    res.writeHead(200, {
      "content-type": types[extname(file)] ?? "application/octet-stream",
      "cache-control": "no-store",
    });
    res.end(await readFile(file));
  } catch (error) {
    res.writeHead(500).end(String(error));
  }
});
await new Promise(r => server.listen(0, "127.0.0.1", r));
const baseUrl = `http://127.0.0.1:${server.address().port}/`;

const results = [];
let failed = false;
for (const name of browsers) {
  const engine = engines[name];
  if (!engine) throw new Error(`unknown browser ${name}`);
  // Playwright 1.65.1 or later: the Firefox builds of 1.62.1 and earlier (revision 1543 and older) hang at
  // launch on macOS 27. Default launch options work; no sandbox changes are needed.
  const launchOptions = { headless: !args.headed, timeout: 60000 };
  let browser;
  try {
    browser = await engine.launch(launchOptions);
  } catch (error) {
    // The whole error: Playwright puts the missing libraries or the browser's own output after its first line.
    const entry = { browser: name, ok: false, launchError: String(error?.stack ?? error) };
    results.push(entry);
    failed = true;
    console.log(`FAIL ${name}: could not launch: ${entry.launchError}`);
    continue;
  }
  const context = await browser.newContext();
  const tab = await context.newPage();
  const consoleErrors = [], pageErrors = [], logs = [];
  tab.on("console", m => {
    const line = `${m.type()}: ${m.text()}`;
    logs.push(line);
    if (m.type() === "error" && !(ignoreConsole && ignoreConsole.test(m.text()))) consoleErrors.push(m.text());
  });
  tab.on("pageerror", e => pageErrors.push(e.stack || `${e.name}: ${e.message}`));
  const entry = { browser: name, version: browser.version() };
  try {
    await tab.goto(baseUrl + page, { waitUntil: "load", timeout });
    if (actions) {
      entry.result = await actions(tab, {
        browserName: name, baseUrl, timeout,
        waitForResult: () => waitForSpike(tab, timeout),
      });
    } else {
      entry.result = await waitForSpike(tab, timeout);
    }
  } catch (error) {
    entry.error = String(error?.stack ?? error);
  }
  entry.consoleErrors = consoleErrors;
  entry.pageErrors = pageErrors;
  entry.logs = logs;
  entry.ok = !entry.error && pageErrors.length === 0 && (args["allow-console-errors"] || consoleErrors.length === 0)
    && (!args["expect-ok"] || entry.result?.ok === true);
  failed ||= !entry.ok;
  results.push(entry);
  console.log(`${entry.ok ? "PASS" : "FAIL"} ${name} ${entry.version}: ${entry.error ?? JSON.stringify(entry.result)}`);
  for (const e of [...pageErrors, ...consoleErrors]) console.log(`  ! ${e}`);
  await browser.close();
}
server.close();

if (args.out) {
  await mkdir(dirname(resolve(args.out)), { recursive: true });
  await writeFile(resolve(args.out), JSON.stringify({ baseUrl: "(local)", page, results }, null, 2));
}
process.exit(failed ? 1 : 0);

async function waitForSpike(tab, ms) {
  await tab.waitForFunction(() => window.__spike !== undefined, null, { timeout: ms });
  return await tab.evaluate(() => window.__spike);
}

function parseArgs(list) {
  const out = {};
  for (let i = 0; i < list.length; i++) {
    const a = list[i];
    if (!a.startsWith("--")) continue;
    const key = a.slice(2);
    const next = list[i + 1];
    if (next === undefined || next.startsWith("--")) out[key] = true;
    else { out[key] = next; i++; }
  }
  return out;
}
