// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using NetWasm.Browser;

/// <summary>Exports for the page only: a JSObject cannot cross into a worker (NWSDK081).</summary>
public static partial class PageExports
{
    // Files dropped on the page: "count:name=text-or-length;…"; every file is released afterwards.
    [JSExport("dropped")]
    public static async Task<string> Dropped(JSObject dataTransfer)
    {
        var dropped = BrowserFiles.FromDataTransfer(dataTransfer);
        var result = dropped.Count + ":";
        foreach (var original in dropped)
        {
            // Through its JavaScript File and back, as a JavaScript library or a channel of the app's own would hand it over.
            using var file = BrowserFiles.FromJSObject(BrowserFiles.ToJSObject(original));
            original.Dispose();
            result += file.Name + "=" + (file.ContentType.StartsWith("text/", StringComparison.Ordinal)
                ? await file.ReadAllTextAsync()
                : (await file.ReadAllBytesAsync()).Length.ToString(System.Globalization.CultureInfo.InvariantCulture)) + ";";
        }

        return result;
    }

    // Files pasted into the page: "name|type|bytes in base64;…", then anything left unreleased.
    [JSExport("pasted")]
    public static async Task<string> Pasted(JSObject clipboardData)
    {
        var result = "";
        foreach (var pasted in BrowserFiles.FromDataTransfer(clipboardData))
        {
            using var file = pasted;
            result += file.Name + "|" + file.ContentType + "|" + Convert.ToBase64String(await file.ReadAllBytesAsync()) + ";";
        }

        var live = CoreChecks.LiveCounts();
        return live == "0,0" ? result : result + "leaked " + live;
    }
}
