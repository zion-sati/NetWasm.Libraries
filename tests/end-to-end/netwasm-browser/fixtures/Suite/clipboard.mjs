// SPDX-License-Identifier: MIT
// The clipboard from real clicks: each click handler calls C# for one step. Writes must succeed in every browser
// (Chromium headless needs the clipboard permission, granted here). Reading back works in Chromium and Firefox; WebKit
// asks the user to confirm a paste, so there a read may be refused, but a value it does give must be right. Playwright's
// WebKit on Windows also refuses to write anything but text, from any page, so only there such a write may be refused.
const PNG = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
const TEXT = "h\u00e9llo \u05e9\u05dc\u05d5\u05dd \u{1F600} <&>";

export default async function (page, ctx) {
  const failures = [], results = {};
  const open = async url => {
    await page.goto(url);
    await page.waitForFunction(() => window.__ready === true, null, { timeout: 60000 });
  };
  const run = async (step, text = "") => {
    await page.evaluate(next => { window.__step = next; window.__clipboard = undefined; }, [step, text]);
    await page.click("#copy");
    await page.waitForFunction(() => window.__clipboard !== undefined, null, { timeout: 15000 });
    return page.evaluate(() => window.__clipboard);
  };
  const check = (name, result, ok) => {
    results[name] = result;
    if (!ok) failures.push(name);
  };
  // Writes, then reads text, HTML and image; `expected` tests the three.
  const roundTrip = async (name, step, text, expected) => {
    const write = await run(step, text);
    const read = await run("read");
    const webkit = ctx.browserName === "webkit";
    const written = write === "ok" || (webkit && process.platform === "win32" && step !== "writeText" && write === "denied");
    check(name, `${write};${read}`, written && ((webkit && read === "denied") || expected(...read.split("|"))));
  };

  const url = ctx.baseUrl + "index.html?mode=clipboard";
  if (ctx.browserName === "chromium") await page.context().grantPermissions(["clipboard-read", "clipboard-write"]);
  await open(url);
  const supported = await run("supported");
  check("supported", supported, supported === "yes");
  await roundTrip("text", "writeText", TEXT, (text, html, image, ...rest) =>
    text === TEXT && html === "null" && image === "null" && rest.length === 0);
  await roundTrip("html", "writeHtml", "bold", (text, html, image, ...rest) =>
    text === "bold" && html.includes("<b>bold</b>") && image === "null" && rest.length === 0);
  await roundTrip("html without plain text", "writeHtmlOnly", "bold", (text, html, image, ...rest) =>
    text === "<b>bold</b>" && html.includes("<b>bold</b>") && image === "null" && rest.length === 0);
  // Each write replaces everything, so nothing of the HTML is left.
  await roundTrip("image", "writeImage", PNG, (text, html, image, ...rest) =>
    text === "" && html === "null" && image === "png" && rest.length === 0);
  await roundTrip("empty text", "writeText", "", (text, html, image, ...rest) =>
    text === "" && html === "null" && image === "null" && rest.length === 0);

  // Whether bytes that are no PNG are refused is the browser's choice; a refusal must arrive as a BrowserException.
  const bad = await run("writeImage", "AQID");
  check("not a PNG", bad, ctx.browserName === "chromium" ? /^error:\w+$/.test(bad) : /^(ok|denied|error:\w+)$/.test(bad));

  // Files arrive with the paste event. A script cannot put a PDF on the clipboard, so here the event is made by hand.
  // Its data is set afterwards, because Firefox leaves out files given to the constructor.
  const pasted = () => page.waitForFunction(() => window.__pasted !== undefined, null, { timeout: 15000 })
    .then(() => page.evaluate(() => window.__pasted), () => "no paste event");
  await page.evaluate(() => {
    window.__pasted = undefined;
    const data = new DataTransfer();
    data.items.add(new File(["%PDF-1.7"], "report.pdf", { type: "application/pdf" }));
    const event = new ClipboardEvent("paste", { bubbles: true, cancelable: true });
    Object.defineProperty(event, "clipboardData", { value: data });
    document.body.dispatchEvent(event);
  });
  const pdf = await pasted();
  check("pasted PDF", pdf, pdf === "report.pdf|application/pdf|JVBERi0xLjc=;");

  // And a real one: an image on the clipboard, pasted with the keyboard, arrives as a PNG file. WebKit may refuse the write.
  if (ctx.browserName !== "webkit") {
    await run("writeImage", PNG);
    await page.evaluate(() => { window.__pasted = undefined; });
    await page.keyboard.press("ControlOrMeta+V");
    const image = await pasted();
    check("pasted image", image.slice(0, 60), /^[^|;]+\|image\/png\|iVBORw0KGgo[^;]+;$/.test(image));
  }

  if (ctx.browserName === "chromium") {
    await page.context().clearPermissions();
    const denied = await run("read");
    check("no permission", denied, denied === "denied");
  }

  // The same app on plain HTTP, which is no secure context, so the browser gives the page no clipboard.
  await page.route("http://insecure.test/**", async route => {
    const asked = new URL(route.request().url());
    await route.fulfill({ response: await route.fetch({ url: ctx.baseUrl + asked.pathname.slice(1) + asked.search }) });
  });
  await open("http://insecure.test/index.html?mode=clipboard");
  const insecure = [await run("supported"), await run("writeText", "x"), await run("read")].join(";");
  check("insecure page", insecure, insecure === "no;unsupported;unsupported");

  return { ok: failures.length === 0, failures, results };
}
