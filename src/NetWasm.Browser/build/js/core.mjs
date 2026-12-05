// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT
//
// NetWasm.Browser.core: the runtime's C#-facing half (results, handles, abort signals) and realm detection.
// Plain function exports, so the same module serves pages, workers and Node.js.

import { runtime } from "./shared.mjs";

// JavaScriptRealm: 1 window, 2 worker, 3 Node.js, 0 unknown.
export function realm() {
  const g = globalThis;
  if (typeof g.document !== "undefined") return 1;
  if (typeof g.WorkerGlobalScope !== "undefined") return 2;
  if (typeof g.process !== "undefined" && g.process.versions?.node) return 3;
  return 0;
}

export function takeString(slot) { const v = runtime.take(slot); return v === undefined || v === null ? "" : String(v); }
export function takeNullableString(slot) { const v = runtime.take(slot); return v === undefined || v === null ? null : String(v); }
export function takeBytes(slot) { const v = runtime.take(slot); return v instanceof Uint8Array ? v : new Uint8Array(v ?? 0); }
export function takeDouble(slot) { return Number(runtime.take(slot) ?? 0); }
export function takeInt32(slot) { return Number(runtime.take(slot) ?? 0) | 0; }
export function takeDoubles(slot) {
  const v = runtime.take(slot);
  return Array.isArray(v) || ArrayBuffer.isView(v) ? Float64Array.from(v, x => Number(x) || 0) : new Float64Array(0);
}
export function takeStrings(slot) { const v = runtime.take(slot); return Array.isArray(v) ? v.map(x => String(x ?? "")) : []; }
export function drop(slot) { runtime.take(slot); }

export function release(id) { runtime.release(id); }
export function createAbort() { return runtime.keep(new AbortController()); }
export function abort(id) { runtime.get(id)?.abort(); }

export function liveSlots() { return runtime.stats().slots; }
export function liveHandles() { return runtime.stats().handles; }
