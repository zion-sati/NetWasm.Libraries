// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT
//
// NetWasm.Browser.fetch: HTTP with the platform's fetch, in pages, workers and Node.js. Responses live in the
// handle table; their bodies are read as text, as bytes, or chunk by chunk into a C# buffer (a memory view).

import { runtime, codes } from "./shared.mjs";

const CREDENTIALS = ["same-origin", "omit", "include"];
const MODES = ["cors", "same-origin", "no-cors"];
const CACHES = ["default", "no-store", "reload", "no-cache", "force-cache", "only-if-cached"];
const REDIRECTS = ["follow", "error", "manual"];
// fetch reports a request that got no response as a TypeError.
const network = e => (e?.name === "TypeError" ? codes.NetworkError : undefined);
const aborted = signal => signal.reason ?? new DOMException("The operation was aborted.", "AbortError");

function abortable(promise, abortId, onAbort) {
  const signal = runtime.signal(abortId);
  if (!signal) return promise;
  if (signal.aborted) { onAbort?.(); return Promise.reject(aborted(signal)); }
  return new Promise((resolve, reject) => {
    const stop = () => { onAbort?.(); reject(aborted(signal)); };
    signal.addEventListener("abort", stop, { once: true });
    promise.then(
      value => { signal.removeEventListener("abort", stop); resolve(value); },
      error => { signal.removeEventListener("abort", stop); reject(error); });
  });
}

export function send(method, url, headerPairs, bodyKind, bodyText, bodyBytes, contentType,
                     credentials, mode, cache, redirect, referrerPolicy, keepalive, abortId) {
  return runtime.settle(async () => {
    const headers = new Headers();
    for (let i = 0; i + 1 < headerPairs.length; i += 2) headers.append(headerPairs[i], headerPairs[i + 1]);
    if (bodyKind !== 0 && contentType && !headers.has("content-type")) headers.set("content-type", contentType);
    // Only non-default options are passed, so hosts that lack one (Node.js has no HTTP cache) still work.
    const init = { method, headers };
    if (credentials) init.credentials = CREDENTIALS[credentials];
    if (mode) init.mode = MODES[mode];
    if (cache) init.cache = CACHES[cache];
    if (redirect) init.redirect = REDIRECTS[redirect];
    if (referrerPolicy) init.referrerPolicy = referrerPolicy;
    if (keepalive) init.keepalive = true;
    const signal = runtime.signal(abortId);
    if (signal) init.signal = signal;
    if (bodyKind === 1) init.body = bodyText; else if (bodyKind === 2) init.body = bodyBytes;
    const response = await fetch(url, init);
    return runtime.keep({ response, reader: null, pending: null });
  }, network);
}

const state = id => runtime.get(id);
export function status(id) { return state(id)?.response.status ?? 0; }
export function statusText(id) { return state(id)?.response.statusText ?? ""; }
export function finalUrl(id) { return state(id)?.response.url ?? ""; }
export function redirected(id) { return state(id)?.response.redirected ? 1 : 0; }
export function headers(id) {
  const flat = [];
  for (const [name, value] of state(id)?.response.headers ?? []) flat.push(name, value);
  return flat;
}

const cancelBody = s => () => { s.response.body?.cancel?.().catch(() => {}); };
export function text(id, abortId) {
  const s = state(id);
  return runtime.settle(() => abortable(s.response.text(), abortId, cancelBody(s)), network);
}
export function bytes(id, abortId) {
  const s = state(id);
  return runtime.settle(async () => new Uint8Array(await abortable(s.response.arrayBuffer(), abortId, cancelBody(s))), network);
}

// 1 when the body can be read in chunks, 0 when there is none (as for HEAD).
export function openReader(id) {
  const s = state(id);
  if (!s?.response.body) return 0;
  s.reader = s.response.body.getReader();
  return 1;
}

// Fills the view; returns the bytes written (0 at the end) or a negative failure result.
export async function readInto(id, view, abortId) {
  const s = state(id);
  try {
    let chunk = s.pending;
    s.pending = null;
    if (!chunk) {
      const read = await abortable(s.reader.read(), abortId, () => { s.reader.cancel().catch(() => {}); });
      if (read.done) return 0;
      chunk = read.value;
    }
    const n = Math.min(chunk.length, view.length);
    view.set(n === chunk.length ? chunk : chunk.subarray(0, n), 0);
    if (n < chunk.length) s.pending = chunk.subarray(n);
    return n;
  } catch (e) {
    return runtime.fail(e, network(e));
  } finally {
    view.dispose();
  }
}

export function close(id) {
  const s = state(id);
  if (!s) return;
  if (s.reader) s.reader.cancel().catch(() => {});
  else if (!s.response.bodyUsed) s.response.body?.cancel?.().catch(() => {});
  runtime.release(id);
}
