// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT
//
// NetWasm.Browser.clipboard: navigator.clipboard. Pages only; browsers require a user gesture.

import { runtime } from "./shared.mjs";

const clipboard = () => globalThis.navigator?.clipboard;
export function supported() { return clipboard() ? 1 : 0; }
export function writeText(text) { return runtime.settle(() => clipboard().writeText(text)); }
export function readText() { return runtime.settle(() => clipboard().readText()); }
export function writeHtml(html, text) {
  return runtime.settle(() => clipboard().write([new ClipboardItem({
    "text/html": new Blob([html], { type: "text/html" }),
    "text/plain": new Blob([text], { type: "text/plain" }),
  })]));
}
// clipboard.read() returns items; the first one holding the type answers.
async function readType(type) {
  for (const item of await clipboard().read()) if (item.types.includes(type)) return item.getType(type);
  return undefined;
}
export function readHtml() {
  return runtime.settle(async () => { const blob = await readType("text/html"); return blob ? await blob.text() : undefined; });
}
export function readImage() {
  return runtime.settle(async () => { const blob = await readType("image/png"); return blob ? new Uint8Array(await blob.arrayBuffer()) : undefined; });
}
export function writeImage(png) {
  return runtime.settle(() => clipboard().write([new ClipboardItem({ "image/png": new Blob([png], { type: "image/png" }) })]));
}
