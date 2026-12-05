// Expects JavaScriptRealm.Worker (2) from code running in the worker.
try {
  const { createWorker } = await import("./browser/workers/Worker/Worker.worker-client.mjs");
  const worker = await createWorker();
  try { const realm = await worker.realm(); window.__spike = { ok: realm === 2, realm }; }
  finally { await worker.terminate?.(); }
} catch (e) { window.__spike = { ok: false, error: String(e?.stack ?? e) }; }
