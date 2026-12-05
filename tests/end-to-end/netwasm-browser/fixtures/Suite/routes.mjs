// SPDX-License-Identifier: MIT
// Test endpoints for the suites, served next to the published app by runner/run.mjs --routes.
const readBody = req => new Promise(resolve => { const parts = []; req.on("data", c => parts.push(c)); req.on("end", () => resolve(Buffer.concat(parts))); });
export default async function (req, res, url) {
  const path = url.pathname;
  if (!path.startsWith("/api/")) return false;
  const send = (status, body, headers = {}) => { res.writeHead(status, { "cache-control": "no-store", ...headers }); res.end(body); };
  switch (path) {
    case "/api/text": send(200, "héllo wörld", { "content-type": "text/plain; charset=utf-8", "x-custom": "1" }); return true;
    case "/api/status/404": send(404, "nope", { "content-type": "text/plain" }); return true;
    case "/api/json": send(200, JSON.stringify({ name: "x", count: 3 }), { "content-type": "application/json" }); return true;
    case "/api/notes": {
      const count = Number(url.searchParams.get("count") ?? 2);
      const notes = Array.from({ length: count }, (_, i) => ({ title: "note " + i, done: i % 2 === 1, priority: i, tags: ["t" + i], author: { name: "A" + i, age: i } }));
      send(200, JSON.stringify(notes), { "content-type": "application/json" });
      return true;
    }
    case "/api/bad-json": send(200, "{\"title\":", { "content-type": "application/json" }); return true;
    case "/api/redirect": send(302, "", { location: "/api/text" }); return true;
    case "/api/head": send(200, req.method === "HEAD" ? undefined : "body", { "x-head": "1" }); return true;
    case "/api/echo": {
      const body = (await readBody(req)).toString("utf8");
      const headers = {};
      for (const [k, v] of Object.entries(req.headers)) headers[k] = Array.isArray(v) ? v.join(", ") : String(v);
      send(200, JSON.stringify({ method: req.method, headers, body }), { "content-type": "application/json" });
      return true;
    }
    case "/api/echo-bytes": send(200, await readBody(req), { "content-type": "application/octet-stream" }); return true;
    case "/api/slow": {
      const timer = setTimeout(() => { if (!res.destroyed) send(200, "slow"); }, 3000);
      req.on("close", () => clearTimeout(timer));
      return true;
    }
    case "/api/big": {
      const total = Number(url.searchParams.get("mb") ?? 1) * 1048576;
      res.writeHead(200, { "content-type": "application/octet-stream", "content-length": String(total), "cache-control": "no-store" });
      let sent = 0;
      const pump = () => {
        while (sent < total) {
          const n = Math.min(65536, total - sent), buf = Buffer.allocUnsafe(n);
          for (let i = 0; i < n; i++) buf[i] = (sent + i) % 251;
          sent += n;
          if (!res.write(buf)) { res.once("drain", pump); return; }
        }
        res.end();
      };
      pump();
      return true;
    }
    default: send(404, "no such endpoint"); return true;
  }
}
