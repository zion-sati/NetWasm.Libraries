// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT
//
// NetWasm.Browser.json: JSON parsed and written by the browser. A generated schema describes each C# type; parsing
// flattens a value into columns that cross to C# in a few calls (every string packed into one), and writing builds
// the value back from columns. Schema: s string, n number, b boolean, n? b? nullable, [x] array, <x> object used as
// a string-keyed map, {name:x,...} object (names percent-encoded). C#'s BrowserJson (Managed/) mirrors this file.
// Column markers: string length -1 null, -2 missing; shape -1 null, -2 missing, else array or map length, or 1 for an
// object (a map entry is its key string, then its value);
// a missing number or boolean is NaN; a nullable number or boolean has a shape entry (1 value, 0 null, -2 missing).

import { runtime, codes } from "./shared.mjs";

const compiled = new Map();
function compile(schema) {
  let node = compiled.get(schema);
  if (node) return node;
  let i = 0;
  const type = () => {
    const c = schema[i++];
    if (c === "s") return { k: "s" };
    if (c === "n" || c === "b") { if (schema[i] === "?") { i++; return { k: c + "?" }; } return { k: c }; }
    if (c === "[" || c === "<") { const of = type(); i++; return { k: c === "[" ? "a" : "m", of }; }
    if (c === "{") {
      const fields = [];
      while (schema[i] !== "}") {
        const colon = schema.indexOf(":", i);
        const name = decodeURIComponent(schema.slice(i, colon));
        i = colon + 1;
        fields.push([name, type()]);
        if (schema[i] === ",") i++;
      }
      i++;
      return { k: "o", fields };
    }
    throw new SyntaxError("Bad browser JSON schema at " + (i - 1));
  };
  node = type();
  compiled.set(schema, node);
  return node;
}

function flatten(value, node, c, present = true) {
  switch (node.k) {
    case "s":
      if (!present) c.lens.push(-2);
      else if (value === null || value === undefined) c.lens.push(-1);
      else { const s = typeof value === "string" ? value : String(value); c.strs.push(s); c.lens.push(s.length); }
      return;
    case "n": c.nums.push(present && typeof value === "number" ? value : NaN); return;
    case "b": c.nums.push(present && value !== undefined && value !== null ? (value ? 1 : 0) : NaN); return;
    case "n?": case "b?":
      if (!present) { c.shape.push(-2); return; }
      if (value === null || value === undefined) { c.shape.push(0); return; }
      c.shape.push(1); c.nums.push(node.k === "n?" ? Number(value) : (value ? 1 : 0)); return;
    case "a":
      if (!present) { c.shape.push(-2); return; }
      if (!Array.isArray(value)) { c.shape.push(-1); return; }
      c.shape.push(value.length);
      for (const item of value) flatten(item, node.of, c);
      return;
    case "m": {
      if (!present) { c.shape.push(-2); return; }
      if (value === null || typeof value !== "object" || Array.isArray(value)) { c.shape.push(-1); return; }
      const keys = Object.keys(value);
      c.shape.push(keys.length);
      for (const key of keys) { c.strs.push(key); c.lens.push(key.length); flatten(value[key], node.of, c); }
      return;
    }
    case "o":
      if (!present) { c.shape.push(-2); return; }
      if (value === null || typeof value !== "object" || Array.isArray(value)) { c.shape.push(-1); return; }
      c.shape.push(1);
      for (const [name, field] of node.fields) flatten(value[name], field, c, Object.prototype.hasOwnProperty.call(value, name));
      return;
  }
}

// The columns of several values of one schema, one after another (C# reads them with one reader).
export function columnsOf(values, schema) {
  const c = { strs: [], lens: [], nums: [], shape: [] }, node = compile(schema);
  for (const value of values) flatten(value, node, c);
  return { str: c.strs.join(""), lens: Int32Array.from(c.lens), nums: Float64Array.from(c.nums), shape: Int32Array.from(c.shape), count: values.length };
}
function columns(value, schema) { return runtime.keep(columnsOf([value], schema)); }

// Settles synchronously when fn does not return a promise, so a sync import gets its result.
function settleNow(fn, mapError) {
  try { return runtime.ok(fn()); } catch (e) { return runtime.fail(e, mapError(e)); }
}
const errors = e => (e?.name === "SyntaxError" ? codes.SyntaxError : e?.name === "TypeError" ? codes.NetworkError : undefined);
export function parse(text, schema) { return settleNow(() => columns(JSON.parse(text), schema), errors); }

// Parses a fetch response's body (a NetWasm.Browser.fetch handle) without the text ever reaching C#.
export function parseResponse(responseId, schema, abortId) {
  return runtime.settle(async () => {
    const state = runtime.get(responseId), signal = runtime.signal(abortId);
    const text = state.response.text();
    if (!signal) return columns(JSON.parse(await text), schema);
    const stop = () => { state.response.body?.cancel?.().catch(() => {}); };
    const body = await new Promise((resolve, reject) => {
      const abort = () => { stop(); reject(signal.reason ?? new DOMException("The operation was aborted.", "AbortError")); };
      if (signal.aborted) return abort();
      signal.addEventListener("abort", abort, { once: true });
      text.then(v => { signal.removeEventListener("abort", abort); resolve(v); },
                e => { signal.removeEventListener("abort", abort); reject(e); });
    });
    return columns(JSON.parse(body), schema);
  }, errors);
}
export function columnString(id) { return runtime.get(id).str; }
export function columnLengths(id) { return runtime.get(id).lens; }
export function columnNumbers(id) { return runtime.get(id).nums; }
export function columnShape(id) { return runtime.get(id).shape; }

const STRING = { k: "s" };
function build(node, c) {
  switch (node.k) {
    case "s": { const n = c.lens[c.l++]; if (n < 0) return null; const s = c.str.substr(c.p, n); c.p += n; return s; }
    case "n": return c.nums[c.n++];
    case "b": return c.nums[c.n++] !== 0;
    case "n?": case "b?": { if (c.shape[c.s++] !== 1) return null; const v = c.nums[c.n++]; return node.k === "n?" ? v : v !== 0; }
    case "a": { const n = c.shape[c.s++]; if (n < 0) return null; const out = new Array(n); for (let i = 0; i < n; i++) out[i] = build(node.of, c); return out; }
    case "m": {
      const n = c.shape[c.s++];
      if (n < 0) return null;
      const out = {};
      for (let i = 0; i < n; i++) { const key = build(STRING, c); out[key] = build(node.of, c); }
      return out;
    }
    case "o": {
      if (c.shape[c.s++] < 0) return null;
      const out = {};
      for (const [name, field] of node.fields) out[name] = build(field, c);
      return out;
    }
  }
}

// The value that columns written by C# describe.
export function valueOf(schema, str, lens, nums, shape) {
  return build(compile(schema), { str, lens, nums, shape, p: 0, l: 0, n: 0, s: 0 });
}
export function stringify(schema, str, lens, nums, shape) { return JSON.stringify(valueOf(schema, str, lens, nums, shape)); }
