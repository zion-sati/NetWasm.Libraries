// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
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

        // Before the browser is asked, so no gesture is needed; a null argument is reported even where there is no clipboard.
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await c.ThrowsAsync<ArgumentNullException>(() => Clipboard.SetTextAsync(null!), "null text");
        await c.ThrowsAsync<ArgumentNullException>(() => Clipboard.SetHtmlAsync(null!), "null HTML");
        await c.ThrowsAsync<ArgumentNullException>(() => Clipboard.SetImageAsync(null!), "null image");
        await c.ThrowsAsync<OperationCanceledException>(() => Clipboard.SetTextAsync("x", cancelled.Token), "cancelled write");
        await c.ThrowsAsync<OperationCanceledException>(() => Clipboard.GetTextAsync(cancelled.Token), "cancelled read");

        c.True(CoreChecks.LiveCounts() == "0,0", "no slots or handles left: " + CoreChecks.LiveCounts());
    }
}

/// <summary>The clipboard from real clicks (fixtures/Suite/clipboard.mjs): one step per click, so each has a gesture
/// of its own.</summary>
public static partial class ClipboardGesture
{
    // The values are joined by "|". A call that throws ends the step with "denied", "unsupported" or "error:<name>".
    [JSExport("clipboardStep")]
    public static async Task<string> Step(string step, string text)
    {
        string result;
        try
        {
            result = await Run(step, text);
        }
        catch (UnauthorizedAccessException)
        {
            result = "denied";
        }
        catch (PlatformNotSupportedException)
        {
            result = "unsupported";
        }
        catch (BrowserException e)
        {
            result = "error:" + e.ErrorName;
        }

        var live = CoreChecks.LiveCounts();
        return live == "0,0" ? result : result + "|leaked " + live;
    }

    private static async Task<string> Run(string step, string text)
    {
        switch (step)
        {
            case "supported":
                return Clipboard.IsSupported ? "yes" : "no";
            case "writeText":
                await Clipboard.SetTextAsync(text);
                return "ok";
            case "writeHtml":
                await Clipboard.SetHtmlAsync("<b>" + text + "</b>", text);
                return "ok";
            case "writeHtmlOnly":
                await Clipboard.SetHtmlAsync("<b>" + text + "</b>");
                return "ok";
            case "writeImage":
                await Clipboard.SetImageAsync(Convert.FromBase64String(text));
                return "ok";
            case "read":
                var plain = await Clipboard.GetTextAsync();
                var html = await Clipboard.GetHtmlAsync();
                var png = await Clipboard.GetImageAsync();
                return plain + "|" + (html ?? "null") + "|" + (png is null ? "null" : IsPng(png) ? "png" : "other");
            default:
                throw new ArgumentException("No such step: " + step);
        }
    }

    private static bool IsPng(byte[] bytes) =>
        bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == (byte)'P' && bytes[2] == (byte)'N' && bytes[3] == (byte)'G';
}
