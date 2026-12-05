// SPDX-License-Identifier: MIT
// Drives the environment events with Playwright's emulation: subscribe in C#, flip color scheme, reduced motion and the
// network, read what C# saw, unsubscribe, flip back, and check nothing more arrives.
export default async function (page) {
  await page.goto(page.url().split("?")[0] + "?mode=events");
  await page.waitForFunction(() => window.__ready === true, null, { timeout: 60000 });
  const report = () => page.evaluate(() => Array.from(window.__app.envReport()));
  await page.evaluate(() => window.__app.envStart());
  await page.emulateMedia({ colorScheme: "dark", reducedMotion: "reduce" });
  await page.context().setOffline(true);
  await page.waitForTimeout(500);
  const during = await report();
  await page.evaluate(() => window.__app.envStop());
  await page.emulateMedia({ colorScheme: "light", reducedMotion: "no-preference" });
  await page.context().setOffline(false);
  await page.waitForTimeout(500);
  const after = await report();
  const [onlineEvents, isOnline, schemeEvents, scheme, motionEvents, reduced, queryEvents, darkMatches] = during;
  const ok = onlineEvents >= 1 && isOnline === 0 && schemeEvents >= 1 && scheme === 1 && motionEvents >= 1 && reduced === 1
    && queryEvents >= 1 && darkMatches === 1 && after[7] === -1 && after[0] === onlineEvents && after[2] === schemeEvents && after[4] === motionEvents && after[6] === queryEvents;
  return { ok, during, after };
}
