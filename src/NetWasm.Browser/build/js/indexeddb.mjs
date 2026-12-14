// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT
//
// NetWasm.Browser.indexeddb: IndexedDB in pages and workers. Open requests, databases, transactions and cursors
// live in the runtime's handle table, and only C# releases them: a released id is reused, so a handle JavaScript
// freed on its own could later name another object. Keys cross as one string and a number column (C#'s
// IndexedDbKey.Encode): 'n' and 'd' take the next number; 's', 'b' (a char per byte) and 'a' take a length from it.
// Values are text, bytes, or JSON text (mode 1, 2, 3); typed values in columns are in indexeddb-json.mjs.

import { runtime } from "./shared.mjs";

const TEXT = 1, BYTES = 2, JSON_TEXT = 3;
const factory = () => globalThis.indexedDB;

export function supported() { try { return typeof factory()?.open === "function" ? 1 : 0; } catch { return 0; } }

const named = (name, message) => new DOMException(message, name);
const finished = () => named("TransactionInactiveError",
  "The transaction has already finished. IndexedDB commits a transaction once its code awaits something other than " +
  "the transaction's own requests (a timer, a fetch, Task.Yield); await only its requests until it is done.");
const early = () => named("TransactionInactiveError",
  "The upgrade's transaction finished before the upgrade callback did: the callback awaited something other than " +
  "the upgrade's own requests (a timer, a fetch, Task.Yield), so the browser committed the upgrade part done. The " +
  "connection was closed.");

// Keys.
function decode(t, nums, c) {
  switch (t[c.p++]) {
    case "n": return nums[c.n++];
    case "d": return new Date(nums[c.n++]);
    case "s": { const n = nums[c.n++], s = t.substr(c.p, n); c.p += n; return s; }
    case "b": {
      const n = nums[c.n++], b = new Uint8Array(n);
      for (let i = 0; i < n; i++) b[i] = t.charCodeAt(c.p + i);
      c.p += n;
      return b.buffer;
    }
    case "a": { const n = nums[c.n++], out = new Array(n); for (let i = 0; i < n; i++) out[i] = decode(t, nums, c); return out; }
  }
  throw new TypeError("Bad IndexedDB key form.");
}
export function keyIn(t, nums) { return t ? decode(t, nums, { p: 0, n: 0 }) : undefined; }
function encode(k, out) {
  if (typeof k === "number") { out.t += "n"; out.n.push(k); }
  else if (typeof k === "string") { out.t += "s" + k; out.n.push(k.length); }
  else if (k instanceof Date) { out.t += "d"; out.n.push(k.getTime()); }
  else if (Array.isArray(k)) { out.t += "a"; out.n.push(k.length); for (const x of k) encode(x, out); }
  else {
    const b = k instanceof ArrayBuffer ? new Uint8Array(k) : new Uint8Array(k.buffer, k.byteOffset, k.byteLength);
    let s = "";
    for (let i = 0; i < b.length; i++) s += String.fromCharCode(b[i]);
    out.t += "b" + s;
    out.n.push(b.length);
  }
}
// A key result is a handle C# reads with keyText and keyNumbers, then releases.
export function keyOut(k) { const out = { t: "", n: [] }; encode(k, out); return runtime.keep({ t: out.t, n: Float64Array.from(out.n) }); }
export function keysOut(list) {
  const out = { t: "a", n: [list.length] };
  for (const k of list) encode(k, out);
  return { t: out.t, n: Float64Array.from(out.n) };
}
export function keyText(id) { return runtime.get(id).t; }
export function keyNumbers(id) { return runtime.get(id).n; }
export function rangeIn(t, nums) {
  if (!t) return null;
  const c = { p: 4, n: 0 };
  const lower = t[0] === "1" ? decode(t, nums, c) : undefined;
  const upper = t[2] === "1" ? decode(t, nums, c) : undefined;
  if (lower !== undefined && upper !== undefined) return IDBKeyRange.bound(lower, upper, t[1] === "1", t[3] === "1");
  return lower !== undefined ? IDBKeyRange.lowerBound(lower, t[1] === "1") : IDBKeyRange.upperBound(upper, t[3] === "1");
}

// Transactions: { tx, done, aborted }. A request on a finished one fails with TransactionInactiveError.
function track(tx) {
  const st = { tx, done: false, aborted: false };
  tx.addEventListener("complete", () => { st.done = true; });
  tx.addEventListener("abort", () => { st.done = true; st.aborted = true; });
  return st;
}
export function source(txId, name, index) {
  const st = runtime.get(txId);
  if (!st || st.done) throw finished();
  let s;
  try {
    s = st.tx.objectStore(name);
  } catch (e) {
    // objectStore throws InvalidStateError only for a finished transaction; Firefox throws it from when the
    // transaction starts committing, before its complete event. The same finished transaction, reported the same way.
    if (e?.name === "InvalidStateError") throw finished();
    throw e;
  }
  return index ? s.index(index) : s;
}

// Runs one request and settles with map(result). A failed request does not abort the transaction (C# decides, by
// disposing the transaction without committing it).
export function request(make, map) {
  return new Promise(resolve => {
    let r;
    try { r = make(); } catch (e) { resolve(runtime.fail(e)); return; }
    r.onsuccess = () => { try { resolve(runtime.ok(map ? map(r.result) : undefined)); } catch (e) { resolve(runtime.fail(e)); } };
    r.onerror = ev => { ev.preventDefault(); ev.stopPropagation(); resolve(runtime.fail(r.error)); };
  });
}

function valueOut(mode, v) {
  if (v === undefined) return undefined;
  if (mode === TEXT) { if (typeof v !== "string") throw named("DataError", "The value is not text."); return v; }
  if (mode === BYTES) {
    if (v instanceof ArrayBuffer) return new Uint8Array(v);
    if (ArrayBuffer.isView(v)) return new Uint8Array(v.buffer, v.byteOffset, v.byteLength);
    throw named("DataError", "The value is not bytes.");
  }
  return JSON.stringify(v);
}
const valueIn = (mode, v) => (mode === JSON_TEXT ? JSON.parse(v) : v);

function write(txId, name, keyT, keyN, mode, value, add, wantKey) {
  return request(() => {
    const s = source(txId, name), key = keyIn(keyT, keyN), v = valueIn(mode, value);
    return add ? s.add(v, key) : s.put(v, key);
  }, k => (wantKey ? keyOut(k) : undefined));
}
export function putText(txId, name, keyT, keyN, mode, value, add, wantKey) { return write(txId, name, keyT, keyN, mode, value, add, wantKey); }
export function putBytes(txId, name, keyT, keyN, value, add, wantKey) { return write(txId, name, keyT, keyN, BYTES, value, add, wantKey); }
export function get(txId, name, index, keyT, keyN, mode) {
  return request(() => source(txId, name, index).get(keyIn(keyT, keyN)), v => valueOut(mode, v));
}
export function getAll(txId, name, index, rangeT, rangeN, limit, mode) {
  return request(() => source(txId, name, index).getAll(rangeIn(rangeT, rangeN), limit > 0 ? limit : undefined),
    list => list.map(v => valueOut(mode, v) ?? ""));
}
export function getAllKeys(txId, name, index, rangeT, rangeN, limit) {
  return request(() => source(txId, name, index).getAllKeys(rangeIn(rangeT, rangeN), limit > 0 ? limit : undefined),
    list => runtime.keep(keysOut(list)));
}
export function count(txId, name, index, rangeT, rangeN) {
  return request(() => source(txId, name, index).count(rangeIn(rangeT, rangeN) ?? undefined), n => n);
}
export function remove(txId, name, keyT, keyN, isRange) {
  return request(() => source(txId, name).delete(isRange ? rangeIn(keyT, keyN) : keyIn(keyT, keyN)));
}
export function clear(txId, name) { return request(() => source(txId, name).clear()); }

// Cursors pause after each batch and continue on the next call, so the records between batches stay in place.
const directions = ["next", "prev", "nextunique", "prevunique"];
export function cursorBegin(txId, name, index, rangeT, rangeN, order) {
  try { return runtime.keep({ txId, name, index, range: rangeIn(rangeT, rangeN), direction: directions[order], req: null, done: false }); }
  catch (e) { return runtime.fail(e); }
}
// Reads up to count records, then settles with a batch handle: keys and primary keys (C#'s batchKeys and friends),
// plus whatever values(list) adds.
export function cursorBatch(cursorId, count, values) {
  const c = runtime.get(cursorId);
  return new Promise(resolve => {
    const keys = [], primary = [], raw = [];
    const finish = () => {
      try { resolve(runtime.ok(runtime.keep({ k: keysOut(keys), p: keysOut(primary), done: c.done, ...values(raw) }))); }
      catch (e) { resolve(runtime.fail(e)); }
    };
    const step = () => {
      const cur = c.req.result;
      if (!cur) { c.done = true; finish(); return; }
      keys.push(cur.key); primary.push(cur.primaryKey); raw.push(cur.value);
      if (keys.length >= count) finish(); else cur.continue();
    };
    try {
      if (c.done) { finish(); return; }
      if (!c.req) c.req = source(c.txId, c.name, c.index).openCursor(c.range, c.direction);
      else { source(c.txId, c.name); c.req.result.continue(); }
      c.req.onsuccess = () => { try { step(); } catch (e) { resolve(runtime.fail(e)); } };
      c.req.onerror = ev => { ev.preventDefault(); ev.stopPropagation(); resolve(runtime.fail(c.req.error)); };
    } catch (e) { resolve(runtime.fail(e)); }
  });
}
export function cursorNext(cursorId, count, mode) {
  return cursorBatch(cursorId, count, list => ({ v: list.map(v => valueOut(mode, v) ?? "") }));
}
export function batchKeys(id) { return runtime.get(id).k.t; }
export function batchKeyNumbers(id) { return runtime.get(id).k.n; }
export function batchPrimaryKeys(id) { return runtime.get(id).p.t; }
export function batchPrimaryKeyNumbers(id) { return runtime.get(id).p.n; }
export function batchValues(id) { return runtime.get(id).v; }
export function batchDone(id) { return runtime.get(id).done ? 1 : 0; }

// Opening: each step settles when the open request reaches its upgrade ([1, old, new]) or its end ([0, 0, version]).
function emit(st, result) { if (st.waiter) { const w = st.waiter; st.waiter = null; w(result); } else st.events.push(result); }
export function open(name, version) {
  try {
    const req = factory().open(name, version);
    const st = { req, events: [], waiter: null, upgrade: null, callbackDone: true, early: false, aborted: false, onBlocked: null };
    req.onupgradeneeded = ev => {
      st.upgrade = track(req.transaction);
      st.callbackDone = false;
      req.transaction.addEventListener("complete", () => { if (!st.callbackDone) st.early = true; });
      emit(st, runtime.ok([1, ev.oldVersion, ev.newVersion]));
    };
    // Success means the upgrade's transaction committed: before the callback finished, it committed early. (Firefox
    // can deliver success before the transaction's complete event reaches the listener above.)
    req.onsuccess = () => {
      if (st.upgrade && !st.callbackDone) st.early = true;
      if (st.early || st.aborted) {
        req.result.close();
        emit(st, runtime.fail(st.early ? early() : named("AbortError", "The upgrade was aborted.")));
        return;
      }
      emit(st, runtime.ok([0, 0, req.result.version]));
    };
    req.onerror = ev => { ev.preventDefault(); emit(st, runtime.fail(req.error)); };
    req.onblocked = () => st.onBlocked?.(1);
    return runtime.keep(st);
  } catch (e) { return runtime.fail(e); }
}
export function openStep(openId) {
  const st = runtime.get(openId);
  return new Promise(resolve => { if (st.events.length) resolve(st.events.shift()); else st.waiter = resolve; });
}
export function watchOpen(openId, fn) { const st = runtime.get(openId); st.onBlocked = fn; return { dispose() { st.onBlocked = null; } }; }
export function upgradeTransaction(openId) { return runtime.keep(runtime.get(openId).upgrade); }
// The callback finished: if its transaction can no longer take a request, the transaction ended first (the browser
// may not have delivered the transaction's events yet, so they cannot tell). A count is harmless if it is active.
export function upgradeFinished(openId) {
  const st = runtime.get(openId), up = st.upgrade;
  st.callbackDone = true;
  if (st.aborted || st.early) return;
  if (up.done) { st.early = true; return; }
  const names = up.tx.objectStoreNames;
  if (names.length) { try { up.tx.objectStore(names[0]).count(); } catch { st.early = true; } }
}
export function abortUpgrade(openId) { const st = runtime.get(openId); try { st.upgrade.tx.abort(); st.aborted = true; } catch { /* already finished */ } }
export function openDatabase(openId) {
  const db = runtime.get(openId).req.result;
  const d = { db, closed: false, listener: null };
  db.onversionchange = () => { if (d.listener) d.listener(2); else { db.close(); d.closed = true; } };
  db.onclose = () => { d.closed = true; };
  return runtime.keep(d);
}
export function watchDatabase(dbId, fn) { const d = runtime.get(dbId); d.listener = fn; return { dispose() { d.listener = null; } }; }
export function storeNames(dbId) { return Array.from(runtime.get(dbId).db.objectStoreNames); }
export function isClosed(dbId) { return runtime.get(dbId).closed ? 1 : 0; }
export function close(dbId) { const d = runtime.get(dbId); d.db.close(); d.closed = true; }
export function deleteDatabase(name) {
  return new Promise(resolve => {
    try {
      const req = factory().deleteDatabase(name);
      req.onsuccess = () => resolve(0);
      req.onerror = ev => { ev.preventDefault(); resolve(runtime.fail(req.error)); };
    } catch (e) { resolve(runtime.fail(e)); }
  });
}
export function databaseNames() {
  return runtime.settle(async () => (await factory().databases()).map(d => d.name));
}

export function begin(dbId, stores, mode) {
  try { return runtime.keep(track(runtime.get(dbId).db.transaction(stores, mode === 1 ? "readwrite" : "readonly"))); }
  catch (e) { return runtime.fail(e); }
}
export function commit(txId) {
  const st = runtime.get(txId);
  return new Promise(resolve => {
    const failed = () => runtime.fail(st.tx.error ?? named("AbortError", "The transaction was aborted."));
    // Finished before CommitAsync: aborted, or committed by the browser when the code awaited something else, which
    // throws so that await gets found, although the data is written.
    if (st.done) { resolve(st.aborted ? failed() : runtime.fail(finished())); return; }
    // commit() refuses a transaction that is no longer active: the browser is committing it on its own because the
    // code awaited something else, and its complete event has not come yet (the code resumed in the browser's next
    // task, say). That is the finished transaction above, reported once it completes.
    let committing = false;
    try { st.tx.commit?.(); } catch { committing = true; }
    st.tx.addEventListener("complete", () => resolve(committing ? runtime.fail(finished()) : 0));
    st.tx.addEventListener("abort", () => resolve(failed()));
  });
}
export function abort(txId) { const st = runtime.get(txId); if (!st.done) { try { st.tx.abort(); } catch { /* finishing */ } } }

// Schema, inside an upgrade's transaction.
const schemaDb = txId => runtime.get(txId).tx.db;
const attempt = fn => { try { fn(); return 0; } catch (e) { return runtime.fail(e); } };
export function createStore(txId, name, keyPath, autoIncrement) {
  return attempt(() => {
    const options = {};
    if (keyPath) options.keyPath = keyPath;
    if (autoIncrement) options.autoIncrement = true;
    schemaDb(txId).createObjectStore(name, options);
  });
}
export function deleteStore(txId, name) { return attempt(() => schemaDb(txId).deleteObjectStore(name)); }
export function upgradeStoreNames(txId) { return Array.from(schemaDb(txId).objectStoreNames); }
export function storeKeyPath(txId, name) { const p = runtime.get(txId).tx.objectStore(name).keyPath; return p === null || p === undefined ? null : String(p); }
export function storeAutoIncrement(txId, name) { return runtime.get(txId).tx.objectStore(name).autoIncrement ? 1 : 0; }
export function indexNames(txId, name) { return Array.from(runtime.get(txId).tx.objectStore(name).indexNames); }
export function createIndex(txId, store, name, keyPath, unique, multiEntry) {
  return attempt(() => runtime.get(txId).tx.objectStore(store).createIndex(name, keyPath, { unique: unique === 1, multiEntry: multiEntry === 1 }));
}
export function deleteIndex(txId, store, name) { return attempt(() => runtime.get(txId).tx.objectStore(store).deleteIndex(name)); }
