// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;

public static partial class SuiteExports
{
    [JSExport("run")]
    public static async Task<string> Run(string suite)
    {
        var c = new Checks();
        switch (suite)
        {
            case "core": await CoreChecks.Run(c); break;
            case "environment": EnvironmentChecks.Run(c); break;
            case "fetch": await FetchChecks.Run(c); break;
            case "storage": await StorageChecks.Run(c); break;
            case "clipboard": await ClipboardChecks.Run(c); break;
            case "files": await FilesChecks.Run(c); break;
            case "json": await JsonChecks.Run(c); break;
            case "indexeddb": await IndexedDbChecks.Run(c); break;
            default: c.True(false, "unknown suite " + suite); break;
        }

        return c.Report();
    }
}
