// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using NetWasm.Browser;

/// <summary>Local and session storage, and the storage manager.</summary>
internal static class StorageChecks
{
    public static async Task Run(Checks c)
    {
        var page = BrowserEnvironment.Realm == JavaScriptRealm.Window;
        if (page)
        {
            foreach (var store in new[] { LocalStorage.Default, SessionStorage.Default })
            {
                c.True(store.IsAvailable, "available in a page");
                store.Clear();
                c.True(store.Count == 0 && store.Keys.Count == 0, "cleared");
                store.SetItem("a", "1");
                store.SetItem("b", "two");
                c.True(store.GetItem("a") == "1" && store.GetItem("b") == "two" && store.Count == 2, "set and get");
                c.True(store.GetItem("missing") is null && !store.ContainsKey("missing") && store.ContainsKey("a"), "absent key");
                c.True(store.RemoveItem("a") && !store.RemoveItem("a") && store.Count == 1, "remove");
                store.SetItem("item", new Item { Name = "z", Count = 9 }, SuiteJson.Default.Item);
                var item = store.GetItem("item", SuiteJson.Default.Item);
                c.True(item is not null && item.Name == "z" && item.Count == 9, "JSON round trip");
                c.True(store.GetItem("nothing", SuiteJson.Default.Item) is null, "JSON absent key");
                store.Clear();
            }

            LocalStorage.SetItem("static", "yes");
            c.True(LocalStorage.GetItem("static") == "yes" && LocalStorage.ContainsKey("static"), "static shortcuts");
            LocalStorage.Clear();

            var big = new string('x', 20 * 1024 * 1024);
            c.Throws<BrowserException>(() => LocalStorage.SetItem("big", big), "quota exceeded", e => e.Error == BrowserError.QuotaExceeded);
            LocalStorage.Clear();
        }
        else
        {
            c.True(!LocalStorage.IsAvailable && !SessionStorage.IsAvailable, "no web storage in a worker");
            c.Throws<PlatformNotSupportedException>(() => LocalStorage.SetItem("a", "1"), "web storage throws in a worker");
        }

        c.True(StorageManager.IsSupported, "storage manager here");
        var estimate = await StorageManager.EstimateAsync();
        c.True(estimate.Quota > 0 && estimate.Usage >= 0, "estimate");
        _ = await StorageManager.IsPersistedAsync();
        c.True(CoreChecks.LiveCounts() == "0,0", "no slots or handles left: " + CoreChecks.LiveCounts());
    }
}

/// <summary>The clipboard. Playwright's own page evaluation counts as a user gesture, so in a test a write may
/// be allowed or refused; either way it must not fail any other way.</summary>
internal static class ClipboardChecks
{
    public static async Task Run(Checks c)
    {
        if (BrowserEnvironment.Realm == JavaScriptRealm.Window)
        {
            c.True(Clipboard.IsSupported, "clipboard in a page");
            try
            {
                await Clipboard.SetTextAsync("x");
            }
            catch (UnauthorizedAccessException)
            {
            }
            catch (Exception e)
            {
                c.True(false, "clipboard write failed unexpectedly: " + e.Message);
            }
        }
        else
        {
            c.True(!Clipboard.IsSupported, "no clipboard in a worker");
            await c.ThrowsAsync<PlatformNotSupportedException>(() => Clipboard.SetTextAsync("x"), "clipboard throws in a worker");
        }

        c.True(CoreChecks.LiveCounts() == "0,0", "no slots or handles left: " + CoreChecks.LiveCounts());
    }
}

/// <summary>The clipboard from a real click (fixtures/Suite/clipboard.mjs).</summary>
public static partial class ClipboardGesture
{
    // Called from a click handler: writes, then reads back. Returns "write:ok|denied;read:<text>|denied".
    [JSExport("clipboardRoundTrip")]
    public static async Task<string> RoundTrip(string text)
    {
        string write, read;
        try
        {
            await Clipboard.SetTextAsync(text);
            write = "ok";
        }
        catch (UnauthorizedAccessException)
        {
            write = "denied";
        }

        try
        {
            read = await Clipboard.GetTextAsync();
        }
        catch (UnauthorizedAccessException)
        {
            read = "denied";
        }

        return "write:" + write + ";read:" + read + ";" + await Rich();
    }

    // HTML and a PNG, written and read back, each step reported: "html:<write>/<read>;image:<write>/<read>", where a
    // step is ok, denied, missing (read found none) or other.
    private static async Task<string> Rich()
    {
        var htmlWrite = await Step(() => Clipboard.SetHtmlAsync("<b>bold</b>", "bold"));
        var htmlRead = await Read(async () =>
        {
            var back = await Clipboard.GetHtmlAsync();
            return back is null ? "missing" : back.Contains("<b>bold</b>", StringComparison.Ordinal) ? "ok" : "other";
        });
        var imageWrite = await Step(() => Clipboard.SetImageAsync(Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==")));
        var imageRead = await Read(async () =>
        {
            var png = await Clipboard.GetImageAsync();
            return png is null ? "missing" : png.Length > 8 && png[1] == (byte)'P' && png[2] == (byte)'N' && png[3] == (byte)'G' ? "ok" : "other";
        });
        return "html:" + htmlWrite + "/" + htmlRead + ";image:" + imageWrite + "/" + imageRead;
    }

    private static async Task<string> Step(Func<Task> action) => await Read(async () => { await action(); return "ok"; });

    private static async Task<string> Read(Func<Task<string>> action)
    {
        try
        {
            return await action();
        }
        catch (UnauthorizedAccessException)
        {
            return "denied";
        }
        catch (BrowserException e)
        {
            return "error:" + e.ErrorName;
        }
    }
}
