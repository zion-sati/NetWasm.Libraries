// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.Browser;
using NetWasm.Browser.Testing;
using TUnit.Assertions;
using TUnit.Core;

namespace NetWasm.Browser.Tests;

public sealed class Thing
{
    public string Name { get; set; } = "";
    public int Count { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Thing))]
internal sealed partial class TestJson : JsonSerializerContext;

internal static class Expect
{
    public static async Task<TException> Throws<TException>(Func<Task> action)
        where TException : Exception
    {
        try
        {
            await action();
        }
        catch (TException e)
        {
            return e;
        }

        throw new InvalidOperationException("Expected " + typeof(TException).Name + ".");
    }

    public static TException Throws<TException>(Action action)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException e)
        {
            return e;
        }

        throw new InvalidOperationException("Expected " + typeof(TException).Name + ".");
    }
}

public sealed class FetchContractTests
{
    [Test]
    public async Task HeaderNamesAreCaseInsensitiveAndKeptLowerCase()
    {
        var headers = new FetchHeaders();
        headers.Add("X-Custom", "a");
        headers.Add("x-custom", "b");
        headers["Content-Type"] = "text/plain";

        await Assert.That(headers["X-CUSTOM"]).IsEqualTo("a, b");
        await Assert.That(headers.GetValues("x-custom").Count).IsEqualTo(2);
        await Assert.That(headers.Contains("content-type")).IsTrue();
        await Assert.That(headers.Remove("X-Custom")).IsTrue();
        await Assert.That(headers.Count).IsEqualTo(1);
        headers["content-type"] = null;
        await Assert.That(headers.Count).IsEqualTo(0);
        await Assert.That(headers["missing"]).IsNull();
    }

    [Test]
    public async Task ContentEncodesTextFormsAndJson()
    {
        var form = FetchContent.Form(new[] { new KeyValuePair<string, string>("a b", "c&d"), new KeyValuePair<string, string>("e", "f") });
        await Assert.That(form.ToText()).IsEqualTo("a+b=c%26d&e=f");
        await Assert.That(form.ContentType).IsEqualTo("application/x-www-form-urlencoded");

        var json = FetchContent.Json(new Thing { Name = "x", Count = 2 }, TestJson.Default.Thing);
        await Assert.That(json.ToText()).IsEqualTo("{\"name\":\"x\",\"count\":2}");
        await Assert.That(json.ContentType).IsEqualTo("application/json");

        var text = FetchContent.Text("héllo");
        await Assert.That(text.ToByteArray().Length).IsEqualTo(6);
    }

    [Test]
    public async Task ResponseBodyReadsOnceAndDisposes()
    {
        var response = new FetchResponse(HttpStatusCode.OK, FetchBody.FromText("body"));
        await Assert.That(await response.ReadAsStringAsync()).IsEqualTo("body");
        await Expect.Throws<InvalidOperationException>(() => response.ReadAsStringAsync());
        response.Dispose();
        await Expect.Throws<ObjectDisposedException>(() => response.ReadAsByteArrayAsync());
    }

    [Test]
    public async Task EnsureSuccessStatusCodeThrowsFetchExceptionWithTheStatus()
    {
        using var response = new FetchResponse(HttpStatusCode.NotFound, statusText: "Not Found");
        var e = Expect.Throws<FetchException>(() => response.EnsureSuccessStatusCode());
        await Assert.That(e.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        await Assert.That(e.Message.Contains("404", StringComparison.Ordinal)).IsTrue();
        await Assert.That(new FetchException().StatusCode).IsNull();
        await Assert.That(new FetchException().Error).IsEqualTo(BrowserError.Network);
    }

    [Test]
    public async Task ShortcutsWorkOnAFakeClient()
    {
        var fetch = new FakeFetchClient()
            .Map("GET", "/text", _ => FakeFetchClient.Text("hi"))
            .Map("GET", "/thing", _ => FakeFetchClient.Json("{\"name\":\"y\",\"count\":3}"))
            .Map("POST", "/things", request => FakeFetchClient.Text(request.Content!.ToText(), HttpStatusCode.Created));

        await Assert.That(await fetch.GetStringAsync("/text")).IsEqualTo("hi");
        var thing = await fetch.GetFromJsonAsync("/thing", TestJson.Default.Thing);
        await Assert.That(thing!.Count).IsEqualTo(3);
        using var created = await fetch.PostAsJsonAsync("/things", new Thing { Name = "z" }, TestJson.Default.Thing);
        await Assert.That(created.StatusCode).IsEqualTo(HttpStatusCode.Created);
        await Assert.That(await created.ReadAsStringAsync()).IsEqualTo("{\"name\":\"z\",\"count\":0}");
        await Expect.Throws<FetchException>(() => fetch.GetStringAsync("/missing"));
        await Assert.That(fetch.Requests.Count).IsEqualTo(4);
        await Assert.That(fetch.Requests[2].Method).IsEqualTo("POST");
    }

    [Test]
    public async Task ErrorsMapToTheExceptionsCallersExpect()
    {
        using var cts = new CancellationTokenSource();
        await Assert.That(BrowserErrors.Create(BrowserError.Abort, "m", default) is OperationCanceledException).IsTrue();
        await Assert.That(BrowserErrors.Create(BrowserError.Timeout, "m", default) is TimeoutException).IsTrue();
        await Assert.That(BrowserErrors.Create(BrowserError.NotAllowed, "m", default) is UnauthorizedAccessException).IsTrue();
        await Assert.That(BrowserErrors.Create(BrowserError.NotSupported, "m", default) is PlatformNotSupportedException).IsTrue();
        var quota = (BrowserException)BrowserErrors.Create(BrowserError.QuotaExceeded, "full", default);
        await Assert.That(quota.ErrorName).IsEqualTo("QuotaExceededError");
        cts.Cancel();
        var cancelled = (OperationCanceledException)BrowserErrors.Create(BrowserError.Timeout, "m", cts.Token);
        await Assert.That(cancelled.CancellationToken).IsEqualTo(cts.Token);
    }

    [Test]
    public async Task InMemoryFilesReadAndStream()
    {
        using var file = BrowserFile.FromBytes("a.txt", Encoding.UTF8.GetBytes("hello"), "text/plain");
        await Assert.That(await file.ReadAllTextAsync()).IsEqualTo("hello");
        using var stream = file.OpenReadStream();
        stream.Position = 1;
        var buffer = new byte[4];
        await Assert.That(await stream.ReadAsync(buffer, 0, 4)).IsEqualTo(4);
        await Assert.That(Encoding.UTF8.GetString(buffer)).IsEqualTo("ello");
    }
}

public sealed class FakeTests
{
    [Test]
    public async Task EnvironmentRaisesEventsWhenValuesChange()
    {
        var environment = new FakeBrowserEnvironment();
        var raised = new List<string>();
        environment.ColorSchemeChanged += (_, _) => raised.Add("scheme");
        environment.OnlineChanged += (_, _) => raised.Add("online");
        environment.ColorScheme = ColorScheme.Dark;
        environment.ColorScheme = ColorScheme.Dark;
        environment.IsOnline = false;

        await Assert.That(string.Join(",", raised)).IsEqualTo("scheme,online");

        using var wide = environment.WatchMediaQuery("(min-width: 900px)");
        var changes = 0;
        wide.Changed += (_, _) => changes++;
        await Assert.That(wide.Matches).IsFalse();
        environment.SetMediaQuery("(min-width: 900px)", true);
        await Assert.That(wide.Matches).IsTrue();
        await Assert.That(changes).IsEqualTo(1);
        environment.Realm = JavaScriptRealm.Worker;
        Expect.Throws<PlatformNotSupportedException>(() => environment.WatchMediaQuery("(x)"));
    }

    [Test]
    public async Task StorageKeepsOrderAndEnforcesItsQuota()
    {
        var storage = new FakeKeyValueStorage { QuotaCharacters = 10 };
        storage.SetItem("a", "1");
        storage.SetItem("b", "2");
        storage.SetItem("a", "one");
        await Assert.That(storage.GetItem("a")).IsEqualTo("one");
        await Assert.That(storage.GetItem("missing")).IsNull();
        await Assert.That(string.Join(",", storage.Keys)).IsEqualTo("a,b");
        var e = Expect.Throws<BrowserException>(() => storage.SetItem("big", "0123456789"));
        await Assert.That(e.Error).IsEqualTo(BrowserError.QuotaExceeded);
        storage.IsAvailable = false;
        Expect.Throws<PlatformNotSupportedException>(() => storage.GetItem("a"));
    }

    [Test]
    public async Task EachClipboardWriteReplacesEverything()
    {
        var clipboard = new FakeClipboard();
        await clipboard.SetHtmlAsync("<b>x</b>", "x");
        await clipboard.SetImageAsync(new byte[] { 1, 2 });
        await Assert.That((await clipboard.GetImageAsync())!.Length).IsEqualTo(2);
        await Assert.That(await clipboard.GetTextAsync()).IsEqualTo("");
        await Assert.That(await clipboard.GetHtmlAsync()).IsNull();

        await clipboard.SetHtmlAsync("<i>y</i>");
        await Assert.That(await clipboard.GetTextAsync()).IsEqualTo("<i>y</i>");
        await Assert.That(await clipboard.GetImageAsync()).IsNull();

        await clipboard.SetImageAsync(new byte[] { 1 });
        await clipboard.SetTextAsync("");
        await Assert.That(await clipboard.GetTextAsync()).IsEqualTo("");
        await Assert.That(await clipboard.GetHtmlAsync()).IsNull();
        await Assert.That(await clipboard.GetImageAsync()).IsNull();
    }

    [Test]
    public async Task ClipboardImagesAreCopied()
    {
        var clipboard = new FakeClipboard();
        var png = new byte[] { 1, 2 };
        await clipboard.SetImageAsync(png);
        png[0] = 9;
        var read = await clipboard.GetImageAsync();
        await Assert.That((int)read![0]).IsEqualTo(1);
        read[1] = 9;
        await Assert.That((int)(await clipboard.GetImageAsync())![1]).IsEqualTo(2);
    }

    [Test]
    public async Task ARefusedClipboardCallChangesNothing()
    {
        var clipboard = new FakeClipboard { Text = "kept" };
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        // A null argument is reported first, as Clipboard.Default does.
        clipboard.DenyAccess = true;
        await Expect.Throws<ArgumentNullException>(() => clipboard.SetTextAsync(null!, cancelled.Token));
        await Expect.Throws<ArgumentNullException>(() => clipboard.SetHtmlAsync(null!, "x", cancelled.Token));
        await Expect.Throws<ArgumentNullException>(() => clipboard.SetImageAsync(null!, cancelled.Token));
        await Expect.Throws<UnauthorizedAccessException>(() => clipboard.GetTextAsync());
        await Expect.Throws<UnauthorizedAccessException>(() => clipboard.SetHtmlAsync("x"));
        await Expect.Throws<UnauthorizedAccessException>(() => clipboard.SetImageAsync(new byte[] { 1 }));

        clipboard.DenyAccess = false;
        await Expect.Throws<OperationCanceledException>(() => clipboard.SetTextAsync("x", cancelled.Token));
        await Expect.Throws<OperationCanceledException>(() => clipboard.GetHtmlAsync(cancelled.Token));

        clipboard.IsSupported = false;
        await Expect.Throws<PlatformNotSupportedException>(() => clipboard.SetTextAsync("x"));
        await Expect.Throws<PlatformNotSupportedException>(() => clipboard.GetImageAsync());

        clipboard.IsSupported = true;
        await Assert.That(await clipboard.GetTextAsync()).IsEqualTo("kept");
        await Assert.That(await clipboard.GetHtmlAsync()).IsNull();
        await Assert.That(await clipboard.GetImageAsync()).IsNull();
    }

    [Test]
    public async Task ClipboardStorageManagerAndFiles()
    {
        var clipboard = new FakeClipboard();
        await clipboard.SetTextAsync("copied");
        await Assert.That(await clipboard.GetTextAsync()).IsEqualTo("copied");
        await clipboard.SetHtmlAsync("<b>x</b>", "x");
        await Assert.That(await clipboard.GetHtmlAsync()).IsEqualTo("<b>x</b>");
        await Assert.That(await clipboard.GetTextAsync()).IsEqualTo("x");
        await Assert.That(await clipboard.GetImageAsync()).IsNull();
        clipboard.DenyAccess = true;
        await Expect.Throws<UnauthorizedAccessException>(() => clipboard.SetTextAsync("x"));

        var manager = new FakeStorageManager { Usage = 5 };
        await Assert.That((await manager.EstimateAsync()).Usage).IsEqualTo(5L);
        await Assert.That(await manager.PersistAsync()).IsTrue();

        var picker = new FakeFilePicker();
        picker.Enqueue(BrowserFile.FromBytes("one.txt", new byte[] { 1 }));
        picker.EnqueueCancel();
        using var picked = await picker.PickAsync();
        await Assert.That(picked!.Name).IsEqualTo("one.txt");
        await Assert.That(await picker.PickAsync()).IsNull();

        var saver = new FakeFileSaver();
        await Assert.That(await saver.SaveAsync("a.txt", new byte[] { 1, 2 })).IsEqualTo(FileSaveMethod.Download);
        var stream = await saver.OpenWriteAsync("b.txt");
        await stream!.WriteAsync(new byte[] { 3 }, 0, 1);
        stream.Dispose();
        await Assert.That(saver.Saved.Count).IsEqualTo(2);
        await Assert.That(saver.Saved[1].Content.Length).IsEqualTo(1);
        saver.Method = FileSaveMethod.None;
        await Assert.That(await saver.OpenWriteAsync("c.txt")).IsNull();
    }
}
