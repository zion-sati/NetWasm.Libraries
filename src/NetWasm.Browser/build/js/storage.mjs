// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT
//
// NetWasm.Browser.storage: localStorage and sessionStorage (pages only; kind 1 local, 2 session) and
// navigator.storage (pages and workers).

import { runtime } from "./shared.mjs";

// Reading localStorage throws where the browser blocks storage, so every access goes through this.
const area = kind => { try { return kind === 1 ? globalThis.localStorage : globalThis.sessionStorage; } catch { return undefined; } };
export function available(kind) { try { const a = area(kind); return a && typeof a.length === "number" ? 1 : 0; } catch { return 0; } }
export function getItem(kind, key) { return area(kind).getItem(key); }
export function setItem(kind, key, value) { try { area(kind).setItem(key, value); return 0; } catch (e) { return runtime.fail(e); } }
export function removeItem(kind, key) { const a = area(kind); const had = a.getItem(key) !== null; a.removeItem(key); return had ? 1 : 0; }
export function clear(kind) { area(kind).clear(); }
export function count(kind) { return area(kind).length; }
export function keys(kind) { const a = area(kind), list = []; for (let i = 0; i < a.length; i++) list.push(a.key(i)); return list; }

const manager = () => globalThis.navigator?.storage;
export function managerSupported() { return typeof manager()?.estimate === "function" ? 1 : 0; }
export function estimate() { return runtime.settle(async () => { const e = await manager().estimate(); return [e.usage ?? 0, e.quota ?? 0]; }); }
export function persist() { return runtime.settle(async () => ((await manager().persist?.()) ? 1 : 0)); }
export function persisted() { return runtime.settle(async () => ((await manager().persisted?.()) ? 1 : 0)); }
