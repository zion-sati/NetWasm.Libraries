// SPDX-License-Identifier: MIT
// The clipboard from a real click: the click handler calls C#, which writes and reads the clipboard. The write must succeed in
// every browser (Chromium headless needs the clipboard permission, granted here). Reading back works in Chromium and
// Firefox; WebKit asks the user to confirm a paste, so there the read may be refused.
export default async function (page, ctx) {
  if (ctx.browserName === "chromium") await page.context().grantPermissions(["clipboard-read", "clipboard-write"]);
  await page.goto(page.url().split("?")[0] + "?mode=clipboard");
  await page.waitForFunction(() => window.__ready === true, null, { timeout: 60000 });
  await page.click("#copy");
  await page.waitForTimeout(1500);
  const result = await page.evaluate(() => window.__clipboard ?? "no result");
  // Then HTML and a PNG are written and read back ("html:…;image:…").
  const [text, rich] = [result.split(";").slice(0, 2).join(";"), result.split(";").slice(2).join(";")];
  const expected = ctx.browserName === "webkit"
    ? (text === "write:ok;read:from C#" || text === "write:ok;read:denied") && /^html:ok\/(ok|denied);image:ok\/(ok|denied)$/.test(rich)
    : text === "write:ok;read:from C#" && rich === "html:ok/ok;image:ok/ok";
  return { ok: expected, result };
}
