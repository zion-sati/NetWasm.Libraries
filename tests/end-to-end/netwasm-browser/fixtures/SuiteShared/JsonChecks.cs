// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Diagnostics;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;
using ContractModels;
using NetWasm.Browser;

/// <summary>Browser JSON, with models and a context from a netstandard2.1 library.</summary>
internal static class JsonChecks
{
    public static async Task Run(Checks c)
    {
        ModelChecks.Run(c.True);
        var json = ModelJson.Default;

        var notes = await Fetch.GetFromJsonAsync("/api/notes", json.NoteArray);
        c.True(notes is { Length: 2 } && notes[1].Title == "note 1" && notes[1].Done && notes[1].Author!.Age == 1, "GET parsed by the browser");
        c.True(notes is not null && notes[0].Priority == 0 && notes[0].Path.Count == 0, "fetched note keeps defaults");

        using (var r = await Fetch.GetAsync("/api/notes?count=1"))
        {
            var one = await r.ReadFromJsonAsync(json.NoteArray);
            c.True(one is { Length: 1 }, "read a response");
            await c.ThrowsAsync<InvalidOperationException>(() => r.ReadFromJsonAsync(json.NoteArray), "a body is read once");
        }

        var sent = new Note { Title = "posted", Tags = new[] { "x" }, Due = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc) };
        using (var r = await Fetch.PostAsJsonAsync("/api/echo", sent, json.Note))
        {
            var echo = await r.ReadFromJsonAsync(SuiteJson.Default.Echo);
            c.True(echo is not null && echo.Body == BrowserJson.Stringify(sent, json.Note), "POST body written by the browser");
            c.True(echo is not null && echo.Headers.TryGetValue("content-type", out var type) && type.StartsWith("application/json", StringComparison.Ordinal), "POST content type");
        }

        await c.ThrowsAsync<BrowserException>(() => Fetch.GetFromJsonAsync("/api/bad-json", json.Note), "invalid JSON over fetch", e => e.Error == BrowserError.Syntax);
        await c.ThrowsAsync<FetchException>(() => Fetch.GetFromJsonAsync("/api/status/404", json.Note), "status checked first");
        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel();
            await c.ThrowsAsync<OperationCanceledException>(() => Fetch.GetFromJsonAsync("/api/notes", json.NoteArray, cancelled.Token), "cancelled");
        }

        using (var r = await Fetch.GetAsync("/api/notes"))
        using (var cancel = new CancellationTokenSource())
        {
            cancel.Cancel();
            await c.ThrowsAsync<OperationCanceledException>(() => r.ReadFromJsonAsync(json.NoteArray, cancel.Token), "parse cancelled");
        }

        if (BrowserEnvironment.Realm == JavaScriptRealm.Window)
        {
            LocalStorage.Default.SetItem("note", sent, json.Note);
            var stored = LocalStorage.Default.GetItem("note", json.Note);
            c.True(stored is not null && stored.Title == "posted" && stored.Due == sent.Due, "storage round trip");
            LocalStorage.Clear();
        }

        // 10,000 notes (about 1 MB), fetched and parsed: by the browser, and by System.Text.Json. Median of 5 each,
        // alternating, after one warm-up of each.
        const string many = "/api/notes?count=10000";
        var browser = new long[5];
        var stj = new long[5];
        _ = await Fetch.GetFromJsonAsync(many, json.NoteArray);
        _ = await Fetch.GetFromJsonAsync(many, SuiteJson.Default.NoteArray);
        for (var i = 0; i < 5; i++)
        {
            var watch = Stopwatch.StartNew();
            var parsed = await Fetch.GetFromJsonAsync(many, json.NoteArray);
            browser[i] = watch.ElapsedMilliseconds;
            c.True(parsed is { Length: 10000 } && parsed[9999].Tags![0] == "t9999", "10,000 notes by the browser");
            watch.Restart();
            var reference = await Fetch.GetFromJsonAsync(many, SuiteJson.Default.NoteArray);
            stj[i] = watch.ElapsedMilliseconds;
            c.True(reference is { Length: 10000 } && reference[9999].Tags![0] == "t9999", "10,000 notes by System.Text.Json");
        }

        Array.Sort(browser);
        Array.Sort(stj);
        Console.WriteLine("json: 10,000 notes fetched and parsed, median of 5: browser " + browser[2] + " ms, System.Text.Json " + stj[2] + " ms");
        c.True(CoreChecks.LiveCounts() == "0,0", "no slots or handles left: " + CoreChecks.LiveCounts());
    }
}
