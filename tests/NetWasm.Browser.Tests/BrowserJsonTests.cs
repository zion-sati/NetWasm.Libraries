// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using NetWasm.Browser;
using NetWasm.Browser.Testing;
using TUnit.Assertions;
using TUnit.Core;

namespace NetWasm.Browser.Tests;

public sealed record Item(string Name, int Count, IReadOnlyList<string> Tags, string Unit = "pcs", double Scale = 1.5);

public sealed class Settings
{
    public required string Theme { get; init; }

    public int FontSize { get; init; } = 14;

    public bool Compact { get; set; }

    public decimal Price { get; init; }

    public Mood Mood { get; init; } = Mood.Calm;
}

public enum Mood
{
    Calm = 1,
    Busy = 2,
}

public readonly record struct Size(double Width, double Height);

public sealed class Blob
{
    public byte[]? Data { get; set; }

    public byte[] Empty { get; set; } = System.Array.Empty<byte>();
}

// Property names as declared (no naming option), as System.Text.Json writes by default.
[BrowserJsonSerializable(typeof(Item))]
[BrowserJsonSerializable(typeof(List<Item>))]
[BrowserJsonSerializable(typeof(Settings))]
[BrowserJsonSerializable(typeof(Size))]
[BrowserJsonSerializable(typeof(Blob))]
internal sealed partial class RecordJson;

#if !NETWASM
// The desktop lane runs the System.Text.Json backend; the browser backend is covered by the browser suites
// (tests/end-to-end/netwasm-browser), which run the same model checks.
public sealed class BrowserJsonTests
{
    [Test]
    public async Task RecordsUsePositionalConstructors()
    {
        var item = BrowserJson.Parse("{\"Name\":\"a\",\"Count\":2,\"Tags\":[\"x\"],\"Unit\":\"kg\"}", RecordJson.Default.Item);
        await Assert.That(item).IsEqualTo(new Item("a", 2, item.Tags, "kg"));
        await Assert.That(item.Tags[0]).IsEqualTo("x");
        await Assert.That(BrowserJson.Stringify(item, RecordJson.Default.Item)).IsEqualTo("{\"Name\":\"a\",\"Count\":2,\"Tags\":[\"x\"],\"Unit\":\"kg\",\"Scale\":1.5}");
    }

    [Test]
    public async Task InitAndRequiredPropertiesAreSet()
    {
        var settings = BrowserJson.Parse("{\"Theme\":\"dark\",\"FontSize\":16,\"Compact\":true}", RecordJson.Default.Settings);
        await Assert.That(settings.Theme).IsEqualTo("dark");
        await Assert.That(settings.FontSize).IsEqualTo(16);
        await Assert.That(settings.Compact).IsTrue();
        var sparse = BrowserJson.Parse("{\"Theme\":\"x\"}", RecordJson.Default.Settings);
        await Assert.That(sparse.Price).IsEqualTo(0m);
        await Assert.That(sparse.FontSize).IsEqualTo(14);
        await Assert.That(sparse.Mood).IsEqualTo(Mood.Calm);
        var item = BrowserJson.Parse("{\"Name\":\"a\"}", RecordJson.Default.Item);
        await Assert.That(item.Count).IsEqualTo(0);
        await Assert.That(item.Tags).IsNull();
        await Assert.That(item.Unit).IsEqualTo("pcs");
        await Assert.That(item.Scale).IsEqualTo(1.5);
        var size = BrowserJson.Parse("{\"Width\":1.5,\"Height\":2}", RecordJson.Default.Size);
        await Assert.That(size).IsEqualTo(new Size(1.5, 2));
    }

    [Test]
    public async Task FakesServeBrowserJson()
    {
        var fetch = new FakeFetchClient()
            .Map("GET", "/items", _ => FakeFetchClient.Json("[{\"Name\":\"a\",\"Count\":1,\"Tags\":[]}]"))
            .Map("POST", "/items", request => FakeFetchClient.Text(request.Content!.ToText(), HttpStatusCode.Created));
        var items = await fetch.GetFromJsonAsync("/items", RecordJson.Default.ListItem);
        await Assert.That(items!.Count).IsEqualTo(1);
        using var created = await fetch.PostAsJsonAsync("/items", new Item("b", 2, new[] { "t" }), RecordJson.Default.Item);
        await Assert.That(await created.ReadAsStringAsync()).IsEqualTo("{\"Name\":\"b\",\"Count\":2,\"Tags\":[\"t\"],\"Unit\":\"pcs\",\"Scale\":1.5}");
        await Assert.That(fetch.Requests[1].Content!.ContentType).IsEqualTo("application/json");

        var storage = new FakeKeyValueStorage();
        storage.SetItem("size", new Size(3, 4), RecordJson.Default.Size);
        await Assert.That(storage.GetItem("size")).IsEqualTo("{\"Width\":3,\"Height\":4}");
        await Assert.That(storage.GetItem("size", RecordJson.Default.Size)).IsEqualTo(new Size(3, 4));
    }

    [Test]
    public async Task ByteArraysAreBase64AsInSystemTextJson()
    {
        var blob = new Blob { Data = new byte[] { 1, 2, 255 } };
        var json = BrowserJson.Stringify(blob, RecordJson.Default.Blob);
        await Assert.That(json).IsEqualTo("{\"Data\":\"AQL/\",\"Empty\":\"\"}");
        var back = BrowserJson.Parse("{\"Data\":\"AQL/\",\"Empty\":null}", RecordJson.Default.Blob);
        await Assert.That(back.Data!.Length).IsEqualTo(3);
        await Assert.That(back.Data[2]).IsEqualTo((byte)255);
        await Assert.That(back.Empty).IsNull();
        await Assert.That(BrowserJson.Stringify(new Blob { Data = null }, RecordJson.Default.Blob)).IsEqualTo("{\"Data\":null,\"Empty\":\"\"}");
    }

    [Test]
    public async Task InvalidJsonIsASyntaxError()
    {
        var e = Expect.Throws<BrowserException>(() => BrowserJson.Parse("[1,", RecordJson.Default.ListItem));
        await Assert.That(e.Error).IsEqualTo(BrowserError.Syntax);
    }
}
#endif
