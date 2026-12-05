// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT
//
// The NetWasm.Browser runtime shared by every module of the package (each module is bundled on its own, so the
// state lives on globalThis under Symbol.for("NetWasm.Browser")). Public contract, version 1, for bindings of
// your own as well:
//   ok(value)   -> 0 for no value, else a positive slot id holding the value (C#: BrowserResult.Take*)
//   fail(error) -> a negative result: -(slot * 256 + code), the slot holding the message (C#: BrowserResult.ThrowIfError)
//   keep(obj) -> handle id; get(id) -> obj; release(id)       (C#: BrowserHandle)
//   signal(id) -> the AbortSignal of an abort id, or undefined for 0 (C#: BrowserAbortSignal)
// Results never throw across the boundary: a failed JavaScript call loses its error on the way to C#.

const KEY = Symbol.for("NetWasm.Browser");

// The error codes of C#'s BrowserError.
export const codes = Object.freeze({
  AbortError: 1, TimeoutError: 2, NotAllowedError: 3, SecurityError: 4, QuotaExceededError: 5, NotFoundError: 6,
  InvalidStateError: 7, NotSupportedError: 8, NetworkError: 9, DataError: 10, ConstraintError: 11, SyntaxError: 12,
  TypeError: 13, RangeError: 14, EncodingError: 15, TransactionInactiveError: 16, ReadOnlyError: 17,
  VersionError: 18, DataCloneError: 19, InvalidAccessError: 20, Unknown: 255,
});

function table() {
  const items = [], free = [];
  let live = 0;
  return {
    put(value) { const id = free.length ? free.pop() : items.length + 1; items[id - 1] = value; live++; return id; },
    get(id) { return id > 0 ? items[id - 1] : undefined; },
    take(id) {
      if (!(id > 0) || id > items.length) return undefined;
      const value = items[id - 1];
      items[id - 1] = undefined; free.push(id); live--;
      return value;
    },
    get size() { return live; },
  };
}

function create() {
  const slots = table(), handles = table();
  const fail = (error, code) => {
    const name = error?.name;
    const known = code ?? codes[name];
    const message = String(error?.message ?? error ?? "");
    const slot = slots.put(known === undefined && name ? `${name}: ${message}` : message);
    return -(slot * 256 + (known ?? codes.Unknown));
  };
  return Object.freeze({
    version: 1,
    codes,
    ok: value => (value === undefined ? 0 : slots.put(value)),
    fail,
    take: slot => slots.take(slot),
    keep: object => handles.put(object),
    get: id => handles.get(id),
    release: id => { handles.take(id); },
    signal: id => (id > 0 ? handles.get(id)?.signal : undefined),
    // Runs fn and turns its value or error into a result; fn may be async.
    async settle(fn, mapError) {
      try { return this.ok(await fn()); } catch (e) { return fail(e, mapError?.(e)); }
    },
    stats: () => ({ slots: slots.size, handles: handles.size }),
  });
}

export const runtime = globalThis[KEY] ??= create();
