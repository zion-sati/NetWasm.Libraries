// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using NetWasm.Browser;

public sealed class Item
{
    public string Name { get; set; } = "";
    public int Count { get; set; }
}

[BrowserJsonOptions(PropertyNaming = BrowserJsonNaming.CamelCase)]
[BrowserJsonSerializable(typeof(Item))]
internal sealed partial class NodeJson;

public static partial class Exports
{
    [JSExport("realm")]
    public static int Realm() => (int)BrowserEnvironment.Realm;

    // Fetch and browser JSON in Node.js, against data: URLs (no server needed).
    [JSExport("fetchAndJson")]
    public static async Task<string> FetchAndJson()
    {
        var text = await Fetch.GetStringAsync("data:text/plain,hello%20node");
        var item = await Fetch.GetFromJsonAsync("data:application/json,%7B%22name%22%3A%22n%22%2C%22count%22%3A2%7D", NodeJson.Default.Item);
        return text + "|" + item!.Name + item.Count + "|" + BrowserJson.Stringify(item, NodeJson.Default.Item);
    }
}
