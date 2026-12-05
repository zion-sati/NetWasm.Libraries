// SPDX-License-Identifier: MIT
// A binding of the test's own, written against NetWasm.Browser's public JavaScript contract (shared.mjs), the way
// an app's own bindings would be.
const rt = () => globalThis[Symbol.for("NetWasm.Browser")];
export function okString(s) { return rt().ok("v:" + s); }
export function okNothing() { return rt().ok(undefined); }
export function okNull() { return rt().ok(null); }
export function okBytes(n) { return rt().ok(Uint8Array.from({ length: n }, (_, i) => i + 1)); }
export function okStrings() { return rt().ok(["a", "b"]); }
export function failWith(name) { return rt().fail(new DOMException("m:" + name, name)); }
export function failCustom() { const e = new Error("m:CustomError"); e.name = "CustomError"; return rt().fail(e); }
export function failString() { return rt().fail("plain"); }
export function slow(ms, abortId) {
  const r = rt(), signal = r.signal(abortId);
  return r.settle(() => new Promise((resolve, reject) => {
    if (signal?.aborted) return reject(signal.reason);
    const t = setTimeout(() => resolve(ms), ms);
    signal?.addEventListener("abort", () => { clearTimeout(t); reject(signal.reason); }, { once: true });
  }));
}
export function keepObject() { return rt().ok(rt().keep({ marker: 42 })); }
export function isKept(id) { return rt().get(id)?.marker === 42; }
export function liveCounts() { const s = rt().stats(); return s.slots + "," + s.handles; }
