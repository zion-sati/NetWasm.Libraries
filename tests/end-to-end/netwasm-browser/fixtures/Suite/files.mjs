// SPDX-License-Identifier: MIT
// Files from real clicks: Playwright answers the file chooser with files and captures the downloads.
import { readFile } from "node:fs/promises";

export default async function (page) {
  await page.goto(page.url().split("?")[0] + "?mode=files");
  await page.waitForFunction(() => window.__ready === true, null, { timeout: 60000 });
  const result = name => page.waitForFunction(n => window.__files[n] !== undefined, name, { timeout: 30000 })
    .then(() => page.evaluate(n => window.__files[n], name));
  const choose = async (id, files) => {
    const [chooser] = await Promise.all([page.waitForEvent("filechooser"), page.click("#" + id)]);
    await chooser.setFiles(files);
    return result(id);
  };
  const downloaded = async id => {
    const [download] = await Promise.all([page.waitForEvent("download"), page.click("#" + id)]);
    return { name: download.suggestedFilename(), text: (await readFile(await download.path())).toString("utf8"), result: await result(id) };
  };
  const out = {};
  out.one = await choose("pickOne", { name: "note.txt", mimeType: "text/plain", buffer: Buffer.from("hello file!") });
  out.many = await choose("pickMany", [
    { name: "a.txt", mimeType: "text/plain", buffer: Buffer.from("a") },
    { name: "b.bin", mimeType: "application/octet-stream", buffer: Buffer.from([1, 2]) },
  ]);
  out.cancelled = await choose("pickCancelled", []);
  const big = Buffer.alloc(3 * 1048576);
  for (let i = 0; i < big.length; i++) big[i] = i % 251;
  out.big = await choose("pickBig", { name: "big.bin", mimeType: "application/octet-stream", buffer: big });
  out.save = await downloaded("saveDownload");
  out.write = await downloaded("writeDownload");
  // The save dialog: Playwright cannot answer showSaveFilePicker, so a stand-in records what the app writes (a Blob
  // for SaveAsync, chunks for a write stream) and can be told to cancel.
  await page.evaluate(() => {
    window.__saved = {};
    window.showSaveFilePicker = async ({ suggestedName }) => {
      if (window.__cancelSaves) throw new DOMException("The user aborted a request.", "AbortError");
      const parts = [];
      return {
        createWritable: async () => ({
          write: async chunk => { parts.push(chunk instanceof Blob ? await chunk.text() : new TextDecoder().decode(chunk)); },
          close: async () => { window.__saved[suggestedName] = parts.join(""); },
          abort: async () => { window.__saved[suggestedName] = "aborted"; },
        }),
      };
    };
  });
  const clicked = async id => { await page.click("#" + id); return result(id); };
  out.savePicker = { result: await clicked("savePicker"), saved: await page.evaluate(() => window.__saved["picked.txt"]) };
  out.writePicker = { result: await clicked("writePicker"), saved: await page.evaluate(() => window.__saved["streamed.txt"]) };
  await page.evaluate(() => { window.__cancelSaves = true; });
  out.saveCancelled = await clicked("saveCancelled");

  // A drop with two files, as the page would receive it from a drag.
  await page.evaluate(() => {
    const data = new DataTransfer();
    data.items.add(new File(["dropped!"], "drop.txt", { type: "text/plain" }));
    data.items.add(new File([new Uint8Array([1, 2, 3])], "d.bin", { type: "application/octet-stream" }));
    const zone = document.getElementById("dropZone");
    zone.dispatchEvent(new DragEvent("dragover", { dataTransfer: data, bubbles: true, cancelable: true }));
    zone.dispatchEvent(new DragEvent("drop", { dataTransfer: data, bubbles: true, cancelable: true }));
  });
  out.drop = await result("drop");
  out.live = await page.evaluate(() => window.__app.filesLiveCounts());
  const ok = out.one === "note.txt|11|text/plain|hello file!|hello file!|file!|dated"
    && out.many === "2:a.txt;b.bin;"
    && (out.cancelled === "null" || out.cancelled === "cancelled")
    && out.big === `${3 * 1048576}:0`
    && out.save.name === "out.txt" && out.save.text === "saved by C#" && out.save.result === "2"
    && out.write.name === "parts.txt" && out.write.text === "one,two,three" && out.write.result === "written"
    && out.savePicker.result === "1" && out.savePicker.saved === "via picker"
    && out.writePicker.result === "written" && out.writePicker.saved === "a,b"
    && out.saveCancelled === "None|null"
    && out.drop === "2:drop.txt=dropped!;d.bin=3;"
    && out.live === "0,0";
  return { ok, ...out };
}
