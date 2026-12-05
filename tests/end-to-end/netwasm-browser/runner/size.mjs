// SPDX-License-Identifier: MIT
// Size harness: publishes NetWasm projects in Release and reports .wasm and JS sizes after Brotli (quality 11).
//   node size.mjs [--config size.json] [--out results.json] [--no-build]
// The config lists entries { name, project } (project relative to the config) and checks:
//   { type: "equal", a, b, toleranceBytes }      the two .wasm sizes must match (an unused API must cost nothing)
//   { type: "maxDelta", base, entry, maxBytes }   entry may add at most maxBytes of .wasm over base
//   { type: "budget", entry, maxBytes }           absolute .wasm budget
import { execFileSync } from "node:child_process";
import { readFileSync, readdirSync, writeFileSync, existsSync, mkdirSync } from "node:fs";
import { basename, dirname, join, resolve } from "node:path";
import { brotliCompressSync, constants } from "node:zlib";

const args = Object.fromEntries(process.argv.slice(2).reduce((acc, a, i, all) => {
  if (a.startsWith("--")) acc.push([a.slice(2), all[i + 1] && !all[i + 1].startsWith("--") ? all[i + 1] : true]);
  return acc;
}, []));
const configPath = resolve(args.config ?? "size.json");
const config = JSON.parse(readFileSync(configPath, "utf8"));
const root = dirname(configPath);
const br = file => brotliCompressSync(readFileSync(file), { params: { [constants.BROTLI_PARAM_QUALITY]: 11 } }).length;

const sizes = {};
for (const entry of config.entries) {
  const project = resolve(root, entry.project);
  const dir = dirname(project), name = basename(project, ".csproj");
  if (!args["no-build"]) execFileSync("dotnet", ["publish", project, "-c", "Release", "-nologo", "-v", "q", ...(entry.publishArgs ?? [])], { stdio: ["ignore", "ignore", "inherit"] });
  const pub = join(dir, "bin", "Release", "net10.0-netwasm", "publish", "browser");
  const wasm = join(pub, `${name}.wasm`);
  if (!existsSync(wasm)) throw new Error(`${entry.name}: no ${wasm}`);
  const js = readdirSync(pub).filter(f => f.endsWith(".mjs")).reduce((n, f) => n + br(join(pub, f)), 0);
  sizes[entry.name] = { wasmBrotli: br(wasm), jsBrotli: js };
}

const failures = [];
for (const c of config.checks ?? []) {
  const w = n => { if (!sizes[n]) throw new Error(`check names unknown entry ${n}`); return sizes[n].wasmBrotli; };
  if (c.type === "equal" && Math.abs(w(c.a) - w(c.b)) > (c.toleranceBytes ?? 0)) failures.push(`${c.a} vs ${c.b}: ${w(c.a)} vs ${w(c.b)} bytes`);
  if (c.type === "maxDelta" && w(c.entry) - w(c.base) > c.maxBytes) failures.push(`${c.entry} adds ${w(c.entry) - w(c.base)} bytes over ${c.base} (max ${c.maxBytes})`);
  if (c.type === "budget" && w(c.entry) > c.maxBytes) failures.push(`${c.entry}: ${w(c.entry)} bytes (budget ${c.maxBytes})`);
}

const kb = n => (n / 1024).toFixed(1);
console.log("| Entry | .wasm (Brotli) | JS (Brotli) |\n|---|---:|---:|");
for (const [n, s] of Object.entries(sizes)) console.log(`| ${n} | ${kb(s.wasmBrotli)} KB | ${kb(s.jsBrotli)} KB |`);
for (const f of failures) console.log(`FAIL ${f}`);
if (!failures.length) console.log(`all ${config.checks?.length ?? 0} checks passed`);
if (args.out) { mkdirSync(dirname(resolve(args.out)), { recursive: true }); writeFileSync(resolve(args.out), JSON.stringify({ sizes, failures }, null, 2)); }
process.exit(failures.length ? 1 : 0);
