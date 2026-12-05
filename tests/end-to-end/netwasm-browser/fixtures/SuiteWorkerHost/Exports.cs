// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices.JavaScript;
using NetWasm.Browser;

public static partial class Exports
{
    private static BrowserFileShare? share;

    [JSExport("ping")]
    public static int Ping() => 1;

    // File hand-off, page side: offers a file (as a picked one would be) to the worker and returns the token.
    [JSExport("shareFile")]
    public static string ShareFile(JSObject file)
    {
        using var picked = BrowserFiles.FromJSObject(file);
        share = BrowserFiles.Share(picked);
        return share.Token;
    }

    [JSExport("stopSharing")]
    public static void StopSharing()
    {
        share?.Dispose();
        share = null;
    }
}
