// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT
//
// NetWasm.Browser.environment: environment facts and change notifications. Works in pages and workers; where a
// realm lacks a signal, the getter returns its default and the subscription never fires.

import { runtime } from "./shared.mjs";

const g = globalThis;
const hasWindow = () => typeof g.matchMedia === "function" && typeof g.document !== "undefined";
const query = q => (hasWindow() ? g.matchMedia(q) : null);
const none = { dispose() {} };
const listen = (target, events, fn) => {
  if (!target?.addEventListener) return none;
  for (const e of events) target.addEventListener(e, fn);
  return { dispose() { for (const e of events) target.removeEventListener(e, fn); } };
};
const watchQuery = (q, fn) => {
  const list = query(q);
  return list ? listen(list, ["change"], () => fn(list.matches ? 1 : 0)) : none;
};

export function online() { return g.navigator && typeof g.navigator.onLine === "boolean" ? (g.navigator.onLine ? 1 : 0) : 1; }
export function visible() { return typeof g.document !== "undefined" ? (g.document.visibilityState === "hidden" ? 0 : 1) : 1; }
export function colorScheme() { return query("(prefers-color-scheme: dark)")?.matches ? 1 : 0; }
export function reducedMotion() { return query("(prefers-reduced-motion: reduce)")?.matches ? 1 : 0; }
export function pixelRatio() { return hasWindow() ? Number(g.devicePixelRatio) || 1 : 1; }
export function languages() {
  const n = g.navigator;
  const list = n?.languages?.length ? n.languages : n?.language ? [n.language] : [];
  return Array.from(list, String);
}

// Kinds: 1 online, 2 visibility, 3 colour scheme, 4 reduced motion, 5 pixel ratio, 6 languages.
export function subscribe(kind, fn) {
  switch (kind) {
    case 1: return listen(g, ["online", "offline"], () => fn(online()));
    case 2: return typeof g.document !== "undefined" ? listen(g.document, ["visibilitychange"], () => fn(visible())) : none;
    case 3: return watchQuery("(prefers-color-scheme: dark)", fn);
    case 4: return watchQuery("(prefers-reduced-motion: reduce)", fn);
    case 5: {
      if (!hasWindow()) return none;
      // A resolution query matches only the current ratio, so re-arm it at each change.
      let current = none, disposed = false;
      const arm = () => {
        current = listen(g.matchMedia(`(resolution: ${pixelRatio()}dppx)`), ["change"], () => {
          current.dispose();
          if (!disposed) { arm(); fn(0); }
        });
      };
      arm();
      return { dispose() { disposed = true; current.dispose(); } };
    }
    case 6: return listen(g, ["languagechange"], () => fn(0));
    default: return none;
  }
}

// Media queries are kept in the handle table: 0 means there is no matchMedia here.
export function mediaQuery(q) { const list = query(q); return list ? runtime.keep(list) : 0; }
export function mediaMatches(id) { return runtime.get(id)?.matches ? 1 : 0; }
export function watchMediaQuery(id, fn) { const list = runtime.get(id); return list ? listen(list, ["change"], () => fn(list.matches ? 1 : 0)) : none; }
