// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.Browser;

public sealed class Item
{
    public string Name { get; set; } = "";
    public int Count { get; set; }
}

public sealed class Echo
{
    public string Method { get; set; } = "";
    public Dictionary<string, string> Headers { get; set; } = new();
    public string Body { get; set; } = "";
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Item))]
[JsonSerializable(typeof(Echo))]
[JsonSerializable(typeof(ContractModels.Note[]))]
internal sealed partial class SuiteJson : JsonSerializerContext;

/// <summary>Fetch against fixtures/Suite/routes.mjs.</summary>
internal static class FetchChecks
{
    public static async Task Run(Checks c)
    {
        c.True(await Fetch.GetStringAsync("/api/text") == "héllo wörld", "GetStringAsync decodes UTF-8");

        using (var r = await Fetch.GetAsync("/api/text"))
        {
            c.True(r.StatusCode == HttpStatusCode.OK && r.IsSuccessStatusCode, "status 200");
            c.True(r.Headers["X-Custom"] == "1" && r.Headers.Contains("x-custom"), "response header, any case");
            c.True(r.Url.EndsWith("/api/text", StringComparison.Ordinal) && !r.Redirected, "url, not redirected");
            c.True(await r.ReadAsStringAsync() == "héllo wörld", "read text");
            await c.ThrowsAsync<InvalidOperationException>(() => r.ReadAsStringAsync(), "body reads once");
        }

        using (var r = await Fetch.GetAsync("/api/status/404"))
        {
            c.True(r.StatusCode == HttpStatusCode.NotFound && !r.IsSuccessStatusCode, "status 404 is a response");
            c.Throws<FetchException>(() => r.EnsureSuccessStatusCode(), "EnsureSuccessStatusCode", e => e.StatusCode == HttpStatusCode.NotFound);
            c.True(await r.ReadAsStringAsync() == "nope", "404 body");
        }

        var request = FetchRequest.Post("/api/echo", FetchContent.Text("body"));
        request.Headers.Add("X-Test", "a");
        using (var r = await Fetch.SendAsync(request))
        {
            var echo = await r.ReadFromJsonAsync(SuiteJson.Default.Echo);
            c.True(echo is not null && echo.Method == "POST" && echo.Body == "body", "POST text body");
            c.True(echo is not null && echo.Headers.TryGetValue("x-test", out var t) && t == "a", "request header");
            c.True(echo is not null && echo.Headers.TryGetValue("content-type", out var ct) && ct.StartsWith("text/plain", StringComparison.Ordinal), "content type from content");
        }

        using (var r = await Fetch.PostAsync("/api/echo-bytes", FetchContent.Bytes(new byte[] { 0, 1, 2, 255 })))
        {
            var bytes = await r.ReadAsByteArrayAsync();
            c.True(bytes.Length == 4 && bytes[0] == 0 && bytes[3] == 255, "bytes round trip");
        }

        using (var r = await Fetch.PostAsync("/api/echo", FetchContent.Form(new[] { new KeyValuePair<string, string>("a b", "c&d") })))
        {
            var echo = await r.ReadFromJsonAsync(SuiteJson.Default.Echo);
            c.True(echo is not null && echo.Body == "a+b=c%26d", "form body: " + echo?.Body);
        }

        using (var r = await Fetch.GetAsync("/api/redirect"))
        {
            c.True(r.Redirected && r.Url.EndsWith("/api/text", StringComparison.Ordinal) && r.StatusCode == HttpStatusCode.OK, "redirect followed");
        }

        using (var r = await Fetch.SendAsync(FetchRequest.Head("/api/head")))
        {
            c.True(r.Headers["x-head"] == "1", "HEAD headers");
            await using var s = await r.ReadAsStreamAsync();
            c.True(await s.ReadAsync(new byte[16]) == 0, "HEAD has no body");
        }

        using (var r = await Fetch.GetAsync("/api/big?mb=2"))
        {
            await using var stream = await r.ReadAsStreamAsync();
            var buffer = new byte[65536];
            long total = 0, sum = 0;
            int n;
            while ((n = await stream.ReadAsync(buffer)) > 0)
            {
                for (var i = 0; i < n; i++)
                {
                    sum += buffer[i] ^ (int)((total + i) % 251);
                }

                total += n;
            }

            c.True(total == 2 * 1048576 && sum == 0, "stream 2 MiB in order: " + total);
        }

        using (var cts = new CancellationTokenSource(100))
        {
            var sw = Stopwatch.StartNew();
            await c.ThrowsAsync<OperationCanceledException>(() => Fetch.GetAsync("/api/slow", cts.Token), "cancel a request",
                e => e.CancellationToken == cts.Token);
            c.True(sw.ElapsedMilliseconds < 2500, "cancel returns within 2.5 seconds");
        }

        await c.ThrowsAsync<FetchException>(() => Fetch.GetAsync("http://127.0.0.1:9/"), "network failure",
            e => e.StatusCode is null && e.Error == BrowserError.Network);

        var item = await Fetch.GetFromJsonAsync("/api/json", SuiteJson.Default.Item);
        c.True(item is not null && item.Name == "x" && item.Count == 3, "GetFromJsonAsync");
        using (var r = await Fetch.PostAsJsonAsync("/api/echo", new Item { Name = "y", Count = 1 }, SuiteJson.Default.Item))
        {
            var echo = await r.ReadFromJsonAsync(SuiteJson.Default.Echo);
            c.True(echo is not null && echo.Body.Contains("\"name\":\"y\"", StringComparison.Ordinal), "PostAsJsonAsync body");
            c.True(echo is not null && echo.Headers.TryGetValue("content-type", out var ct) && ct.StartsWith("application/json", StringComparison.Ordinal), "JSON content type");
        }

        var disposed = await Fetch.GetAsync("/api/text");
        disposed.Dispose();
        await c.ThrowsAsync<ObjectDisposedException>(() => disposed.ReadAsStringAsync(), "disposed response");

        c.True(CoreChecks.LiveCounts() == "0,0", "no slots or handles left: " + CoreChecks.LiveCounts());
    }
}
