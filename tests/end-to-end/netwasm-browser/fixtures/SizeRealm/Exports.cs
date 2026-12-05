// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices.JavaScript;
using NetWasm.Browser;

public static partial class Exports
{
    [JSExport("run")]
    public static int Run(int x) => x + (int)BrowserEnvironment.Realm;
}
