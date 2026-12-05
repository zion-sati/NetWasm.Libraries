// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT
//
// NetWasm.Browser.indexeddb-json: typed IndexedDB values, stored as the objects their browser JSON describes so key
// paths and indexes read their properties. Values cross in json.mjs's columns. A separate module, so an app using
// only text and bytes stores does not carry the JSON walker.

import { runtime } from "./shared.mjs";
import { request, source, keyIn, keyOut, rangeIn, cursorBatch } from "./indexeddb.mjs";
import { columnsOf, valueOf } from "./json.mjs";

export function put(txId, name, keyT, keyN, add, wantKey, schema, str, lens, nums, shape) {
  return request(() => {
    const s = source(txId, name), key = keyIn(keyT, keyN), v = valueOf(schema, str, lens, nums, shape);
    return add ? s.add(v, key) : s.put(v, key);
  }, k => (wantKey ? keyOut(k) : undefined));
}
// Values settle as a columns handle (json.mjs's columnString and friends read it; valueCount gives the count).
export function get(txId, name, index, keyT, keyN, schema) {
  return request(() => source(txId, name, index).get(keyIn(keyT, keyN)),
    v => (v === undefined ? undefined : runtime.keep(columnsOf([v], schema))));
}
export function getAll(txId, name, index, rangeT, rangeN, limit, schema) {
  return request(() => source(txId, name, index).getAll(rangeIn(rangeT, rangeN), limit > 0 ? limit : undefined),
    list => runtime.keep(columnsOf(list, schema)));
}
export function cursorNext(cursorId, count, schema) { return cursorBatch(cursorId, count, list => columnsOf(list, schema)); }
export function valueCount(id) { return runtime.get(id).count; }
