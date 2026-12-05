// Runs each worker suite in a fresh instance; ok when every suite reports no failures.
const suites = new URLSearchParams(location.search).get("suites")?.split(",") ?? ["core", "environment", "fetch", "storage", "clipboard", "files", "json", "indexeddb"];
const results = {};
try {
  const { createWorker } = await import("./browser/workers/SuiteWorker/SuiteWorker.worker-client.mjs");
  for (const suite of suites) {
    const app = await createWorker();
    try { results[suite] = await app.run(suite); } catch (e) { results[suite] = "threw: " + String(e?.message ?? e); }
    finally { await app.terminate?.(); }
  }
  // File hand-off: a file from the page reaches a NetWasm worker; only its token goes through the worker operation.
  const { open } = await import("./browser/SuiteWorkerHost.mjs");
  const page = await open(), worker = await createWorker();
  try {
    const token = page.shareFile(new File(["handed over"], "shared.txt", { type: "text/plain" }));
    const got = await worker.receiveShared(token);
    page.stopSharing();
    results.handoff = got === "shared.txt=handed over;cancelled;0,0" ? "" : got;
  } catch (e) { results.handoff = "threw: " + String(e?.message ?? e); }
  finally { await worker.terminate?.(); await page.close?.(); }
  window.__spike = { ok: Object.values(results).every(r => r === ""), results };
} catch (e) { window.__spike = { ok: false, error: String(e?.stack ?? e), results }; }
