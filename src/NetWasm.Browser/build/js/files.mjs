// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT
//
// NetWasm.Browser.files: picking files (<input type=file>), reading them (whole, or Blob slices into a C# buffer),
// and saving (showSaveFilePicker where it exists, otherwise a download). Pages only.

import { runtime } from "./shared.mjs";

const g = globalThis;
const aborted = signal => signal.reason ?? new DOMException("The operation was aborted.", "AbortError");
export function supported() { return typeof g.document !== "undefined" ? 1 : 0; }

// Shows the browser's file chooser; resolves with the picked files' handle ids, empty when cancelled.
export function pick(multiple, accept, abortId) {
  return runtime.settle(() => new Promise((resolve, reject) => {
    const input = g.document.createElement("input");
    input.type = "file";
    input.multiple = !!multiple;
    if (accept) input.accept = accept;
    input.style.display = "none";
    g.document.body.append(input);
    const signal = runtime.signal(abortId);
    let settled = false, cancelTimer = 0;
    const finish = () => { settled = true; clearTimeout(cancelTimer); input.remove(); signal?.removeEventListener("abort", stop); };
    const stop = () => { if (settled) return; finish(); reject(aborted(signal)); };
    if (signal?.aborted) return stop();
    signal?.addEventListener("abort", stop, { once: true });
    // Files are kept only by the event that settles the pick, so a late event cannot leak them.
    input.addEventListener("change", () => {
      if (settled) return;
      finish();
      resolve(Float64Array.from(Array.from(input.files ?? [], f => runtime.keep(f))));
    }, { once: true });
    // Some browsers fire cancel and then change for the same pick; wait briefly for a change before calling it off.
    input.addEventListener("cancel", () => {
      if (settled) return;
      cancelTimer = setTimeout(() => { if (!settled) { finish(); resolve(new Float64Array(0)); } }, 250);
    }, { once: true });
    input.click();
  }));
}

export function fromDataTransfer(dataTransfer) {
  return Float64Array.from(Array.from(dataTransfer?.files ?? [], f => runtime.keep(f)));
}

// A File (or Blob) to and from the handle table, e.g. to post a picked file to a worker, which keeps it there.
export function fromFile(f) { return f instanceof Blob ? runtime.keep(f) : 0; }
export function toFile(id) { return runtime.get(id) ?? null; }

// Handing a file to another realm of this origin (a worker) without the worker client: the sharer answers each
// "request" on the token's BroadcastChannel with the File, which the browser clones into the message (a reference to
// the same data; nothing is read). The sharer listens before the token exists anywhere else, so one request is enough.
const shareChannel = token => new BroadcastChannel("NetWasm.Browser.file:" + token);
const newToken = () => Array.from(g.crypto.getRandomValues(new Uint8Array(16)), b => b.toString(16).padStart(2, "0")).join("");
export function share(id) {
  const f = runtime.get(id);
  if (!(f instanceof Blob) || typeof BroadcastChannel === "undefined") return 0;
  const token = newToken(), channel = shareChannel(token);
  channel.onmessage = e => { if (e.data === "request") channel.postMessage(f); };
  return runtime.keep({ token, channel });
}
export function shareToken(id) { return runtime.get(id)?.token ?? ""; }
export function stopSharing(id) { runtime.get(id)?.channel.close(); }
export function receive(token, abortId) {
  return runtime.settle(() => new Promise((resolve, reject) => {
    const signal = runtime.signal(abortId), channel = shareChannel(token);
    const done = () => { channel.close(); signal?.removeEventListener("abort", stop); };
    const stop = () => { done(); reject(aborted(signal)); };
    if (signal?.aborted) return stop();
    signal?.addEventListener("abort", stop, { once: true });
    channel.onmessage = e => { if (e.data instanceof Blob) { done(); resolve(runtime.keep(e.data)); } };
    channel.postMessage("request");
  }));
}

const file = id => runtime.get(id);
export function name(id) { return file(id)?.name ?? ""; }
export function type(id) { return file(id)?.type ?? ""; }
export function size(id) { return file(id)?.size ?? 0; }
export function lastModified(id) { return file(id)?.lastModified ?? 0; }
export function readAll(id) { return runtime.settle(async () => new Uint8Array(await file(id).arrayBuffer())); }
export function readText(id) { return runtime.settle(() => file(id).text()); }

// Fills the view from offset; returns the bytes written (0 at the end) or a negative failure result.
export async function readSlice(id, offset, view) {
  try {
    const blob = file(id), start = Number(offset);
    if (start >= blob.size) return 0;
    const bytes = new Uint8Array(await blob.slice(start, Math.min(blob.size, start + view.length)).arrayBuffer());
    view.set(bytes, 0);
    return bytes.length;
  } catch (e) {
    return runtime.fail(e);
  } finally {
    view.dispose();
  }
}

function download(name, parts, contentType) {
  const url = URL.createObjectURL(new Blob(parts, { type: contentType }));
  const a = g.document.createElement("a");
  a.href = url;
  a.download = name;
  a.style.display = "none";
  g.document.body.append(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 60000);
}

// The save dialog where the browser has one. Resolves with a writable, or null when the user cancels.
async function pickTarget(name, usePicker) {
  if (!usePicker || typeof g.showSaveFilePicker !== "function") return undefined;
  try {
    const handle = await g.showSaveFilePicker({ suggestedName: name });
    return await handle.createWritable();
  } catch (e) {
    if (e?.name === "AbortError") return null;
    throw e;
  }
}

// FileSaveMethod: 0 cancelled, 1 picker, 2 download.
export function save(name, bytes, contentType, usePicker) {
  return runtime.settle(async () => {
    const target = await pickTarget(name, usePicker);
    if (target === null) return 0;
    if (target) { await target.write(new Blob([bytes], { type: contentType })); await target.close(); return 1; }
    download(name, [bytes], contentType);
    return 2;
  });
}

// Resolves with [writer id, method], or [0, 0] when the user cancels.
export function openWriter(name, contentType, usePicker) {
  return runtime.settle(async () => {
    const target = await pickTarget(name, usePicker);
    if (target === null) return [0, 0];
    const id = target ? runtime.keep({ target }) : runtime.keep({ name, contentType, parts: [] });
    return [id, target ? 1 : 2];
  });
}

export async function writeChunk(id, view) {
  try {
    const writer = runtime.get(id), chunk = view.slice();
    if (writer.target) await writer.target.write(chunk); else writer.parts.push(chunk);
    return 0;
  } catch (e) {
    return runtime.fail(e);
  } finally {
    view.dispose();
  }
}

export function closeWriter(id, commit) {
  return runtime.settle(async () => {
    const writer = runtime.get(id);
    runtime.release(id);
    if (!writer) return;
    if (writer.target) { if (commit) await writer.target.close(); else await writer.target.abort(); }
    else if (commit) download(writer.name, writer.parts, writer.contentType);
  });
}
