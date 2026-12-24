// Runs each page suite in a fresh instance; ok when every suite reports no failures. With ?mode=events it only
// opens the app for Playwright to drive (env-events.mjs).
const params = new URLSearchParams(location.search);
const suites = params.get("suites")?.split(",") ?? ["core", "environment", "fetch", "storage", "clipboard", "files", "json", "indexeddb"];
const results = {};
try {
  const { open } = await import("./browser/Suite.mjs");
  if (params.get("mode") === "files") {
    window.__app = await open();
    window.__files = {};
    for (const name of ["pickOne", "pickMany", "pickCancelled", "pickBig", "saveDownload", "writeDownload", "savePicker", "writePicker", "saveCancelled"]) {
      const button = document.createElement("button");
      button.id = name;
      button.textContent = name;
      button.addEventListener("click", async () => { window.__files[name] = String(await window.__app[name]()); });
      document.body.append(button);
    }
    // A drop target: C# reads the dropped files through BrowserFiles.FromDataTransfer.
    const zone = document.createElement("div");
    zone.id = "dropZone";
    zone.textContent = "drop here";
    zone.addEventListener("dragover", e => e.preventDefault());
    zone.addEventListener("drop", async e => { e.preventDefault(); window.__files.drop = await window.__app.dropped(e.dataTransfer); });
    document.body.append(zone);
    window.__ready = true;
  } else if (params.get("mode") === "events" || params.get("mode") === "clipboard") {
    window.__app = await open();
    if (params.get("mode") === "clipboard") {
      const button = document.createElement("button");
      button.id = "copy";
      button.textContent = "copy";
      // Playwright sets the step to run, clicks, and waits for the result.
      button.addEventListener("click", async () => {
        const [step, text] = window.__step;
        try { window.__clipboard = await window.__app.clipboardStep(step, text); } catch (e) { window.__clipboard = "threw: " + String(e?.message ?? e); }
      });
      document.body.append(button);
      document.addEventListener("paste", async e => {
        e.preventDefault();
        try { window.__pasted = await window.__app.pasted(e.clipboardData); } catch (x) { window.__pasted = "threw: " + String(x?.message ?? x); }
      });
    }
    window.__ready = true;
  } else {
    for (const suite of suites) {
      const app = await open();
      try { results[suite] = await app.run(suite); } catch (e) { results[suite] = "threw: " + String(e?.message ?? e); }
      finally { await app.close(); }
    }
    window.__spike = { ok: Object.values(results).every(r => r === ""), results };
  }
} catch (e) { window.__spike = { ok: false, error: String(e?.stack ?? e), results }; }
