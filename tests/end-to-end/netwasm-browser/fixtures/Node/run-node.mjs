// SPDX-License-Identifier: MIT
// Expects JavaScriptRealm.Node (3), and fetch plus browser JSON working. Usage: node run-node.mjs <publish dir>
import { pathToFileURL } from "node:url";
import { resolve } from "node:path";
const { open } = await import(pathToFileURL(resolve(process.argv[2], "Node.node.mjs")).href);
const app = await open();
try {
  const realm = app.realm();
  const fetched = await app.fetchAndJson();
  console.log(`node realm=${realm} fetch=${fetched}`);
  process.exitCode = realm === 3 && fetched === 'hello node|n2|{"name":"n","count":2}' ? 0 : 1;
} finally { await app.close(); }
