// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices.JavaScript;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using NetWasm.Browser;

public sealed class Note
{
    public string Title { get; set; } = "";
    public bool Done { get; set; }
    public int Priority { get; set; }
    public string[] Tags { get; set; } = System.Array.Empty<string>();
}

[BrowserJsonOptions(PropertyNaming = BrowserJsonNaming.CamelCase)]
[BrowserJsonSerializable(typeof(Note))]
[BrowserJsonSerializable(typeof(Note[]))]
internal sealed partial class SizeJson;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Note))]
[JsonSerializable(typeof(Note[]))]
internal sealed partial class SizeStj : JsonSerializerContext;

public static partial class Exports
{
    [JSImport("ping", "size.base")]
    private static partial Task<string> Ping(string s);

    [JSExport("run")]
    public static async Task<string> Run(string url)
    {
        var s = await Ping(url);
#if SIZE_FETCHTEXT
        s += await Fetch.GetStringAsync(url);
#elif SIZE_FETCHTEXTPOST
        var text = await Fetch.GetStringAsync(url);
        using var posted = await Fetch.PostAsync(url, FetchContent.Json(text));
        s += text + posted.StatusCode + await posted.ReadAsStringAsync();
#elif SIZE_FETCHJSON
        var notes = await Fetch.GetFromJsonAsync(url, SizeJson.Default.NoteArray);
        using var posted = await Fetch.PostAsJsonAsync(url, notes![0], SizeJson.Default.Note);
        s += notes[0].Title + posted.StatusCode + await posted.ReadAsStringAsync();
#elif SIZE_FETCHSTJ
        var notes = await Fetch.GetFromJsonAsync(url, SizeStj.Default.NoteArray);
        using var posted = await Fetch.PostAsJsonAsync(url, notes![0], SizeStj.Default.Note);
        s += notes[0].Title + posted.StatusCode + await posted.ReadAsStringAsync();
#elif SIZE_STORAGE
        LocalStorage.SetItem("k", s);
        s = LocalStorage.GetItem("k") ?? "";
#elif SIZE_CLIPBOARD
        await Clipboard.SetTextAsync(s);
        s = await Clipboard.GetTextAsync();
#elif SIZE_FILES
        using var file = await FilePicker.PickAsync();
        s += file is null ? "" : await file.ReadAllTextAsync();
        await FileSaver.SaveAsync("a.txt", new byte[] { 1 });
#elif SIZE_INDEXEDDB
        using (var db = await IndexedDb.OpenAsync("size", 1, u => { u.CreateStore("s"); return Task.CompletedTask; }))
        {
            await using var tx = db.BeginTransaction("s", IndexedDbMode.ReadWrite);
            var store = tx.Store("s");
            await store.PutAsync("k", s);
            s = await store.GetStringAsync("k") ?? "";
            await tx.CommitAsync();
        }
#elif SIZE_INDEXEDDBJSON
        using (var db = await IndexedDb.OpenAsync("size", 1, u => { u.CreateStore("notes", keyPath: "title"); return Task.CompletedTask; }))
        {
            await using var tx = db.BeginTransaction("notes", IndexedDbMode.ReadWrite);
            var notes = tx.Store("notes", SizeJson.Default.Note);
            await notes.PutAsync(new Note { Title = s });
            await foreach (var entry in notes.ReadAsync())
            {
                s += entry.Value.Title;
            }

            await tx.CommitAsync();
        }
#elif SIZE_ENVIRONMENT
        BrowserEnvironment.ColorSchemeChanged += (_, _) => { };
        s += BrowserEnvironment.IsOnline ? "1" : "0";
        s += BrowserEnvironment.ColorScheme;
#endif
        return s;
    }
}
