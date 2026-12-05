// Expects JavaScriptRealm.Window (1) from the static member and from Default.
try {
  const { open } = await import("./browser/Page.mjs");
  const app = await open();
  try {
    const realm = app.realm(), viaDefault = app.realmViaDefault();
    window.__spike = { ok: realm === 1 && viaDefault === 1, realm, viaDefault };
  } finally { await app.close(); }
} catch (e) { window.__spike = { ok: false, error: String(e?.stack ?? e) }; }
