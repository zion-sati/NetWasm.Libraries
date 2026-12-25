# NetWasm.Browser

Browser APIs for NetWasm apps, in idiomatic C#: fetch, files, clipboard, storage, IndexedDB, environment signals and JSON,
without `HttpClient`. An app pays only for the APIs it calls: each family is its own JavaScript module, and an unused
family adds nothing to the app.

| Family | Entry point (static shortcuts and `Default`) | Interface | Page | Worker | Node.js |
|---|---|---|:-:|:-:|:-:|
| Fetch | `Fetch` | `IFetchClient` | ✓ | ✓ | ✓ |
| JSON | `BrowserJson`, `[BrowserJsonSerializable]` | | ✓ | ✓ | ✓ |
| Files | `FilePicker`, `FileSaver`, `BrowserFiles` | `IFilePicker`, `IFileSaver` | ✓ | | |
| Clipboard | `Clipboard` | `IClipboard` | ✓ | | |
| Storage | `LocalStorage`, `SessionStorage`, `StorageManager` | `IKeyValueStorage`, `IStorageManager` | ✓ | manager only | |
| IndexedDB | `IndexedDb` | `IIndexedDb` | ✓ | ✓ | |
| Environment | `BrowserEnvironment` | `IBrowserEnvironment` | ✓ | partly | realm only |

Every family has `IsSupported` (or `IsAvailable`), so code can check before calling.

## Testable by design

Each family has a static `Default` that implements an interface, plus static shortcuts for quick use. Code that
should be unit-tested takes the interface; the app passes `Default`, and tests pass a fake from
[NetWasm.Browser.Testing](https://www.nuget.org/packages/NetWasm.Browser.Testing).

```csharp
public sealed class NotesService(IFetchClient fetch, IKeyValueStorage cache)
{
    public async Task<Note[]> LoadAsync(CancellationToken cancellationToken = default)
    {
        var notes = await fetch.GetFromJsonAsync("/api/notes", AppJson.Default.NoteArray, cancellationToken);
        cache.SetItem("notes", notes!, AppJson.Default.NoteArray);
        return notes!;
    }
}

var service = new NotesService(Fetch.Default, LocalStorage.Default);   // in the app
var test = new NotesService(new FakeFetchClient(), new FakeKeyValueStorage());   // in a test
```

The package also targets `netstandard2.1`, with the interfaces, models and JSON support, so ordinary .NET test
projects and shared libraries can reference it.

## Fetch

```csharp
string text = await Fetch.GetStringAsync("/api/hello");

using var response = await Fetch.SendAsync(new FetchRequest("PUT", "/api/items/1")
{
    Content = FetchContent.Text("hi"),
    Credentials = FetchCredentials.Include,
});
response.EnsureSuccessStatusCode();   // FetchException with the status code otherwise
await using var body = await response.ReadAsStreamAsync();   // or ReadAsStringAsync, ReadAsByteArrayAsync
```

- A request that gets no response throws `FetchException`; a `CancellationToken` aborts the request (and the body
  read) in the browser.
- Headers are case-insensitive. Bodies are text, bytes, forms or JSON.
- Responses can be streamed: each `ReadAsync` fills your buffer in place.

## JSON parsed by the browser

Mark a context with the types it handles; a source generator in the package writes the rest. The browser parses and
writes the JSON (`JSON.parse`, `JSON.stringify`) and only the values cross into Wasm, which adds a few kilobytes to an
app instead of System.Text.Json's 160 KB or so, and parses large payloads faster.

```csharp
[BrowserJsonOptions(PropertyNaming = BrowserJsonNaming.CamelCase)]
[BrowserJsonSerializable(typeof(Note))]
[BrowserJsonSerializable(typeof(Note[]))]
internal partial class AppJson;

Note[]? notes = await Fetch.GetFromJsonAsync("/api/notes", AppJson.Default.NoteArray);
using var created = await Fetch.PostAsJsonAsync("/api/notes", note, AppJson.Default.Note);
string json = BrowserJson.Stringify(note, AppJson.Default.Note);
```

- Supported: strings, booleans, numbers, enums (as numbers), `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`,
  `TimeSpan` and `Guid` (as strings), `byte[]` (as base64, like System.Text.Json), their nullable forms, arrays, lists, string-keyed dictionaries, and classes,
  structs and records with a public parameterless or positional constructor. `[JsonPropertyName]`, `[JsonIgnore]`,
  `init` and `required` properties are honoured.
- Properties the JSON lacks keep their defaults, and unknown JSON properties are ignored. Invalid JSON throws
  `BrowserException` with `BrowserError.Syntax`.
- A fetched body is parsed where it is, so its text never crosses into Wasm.
- On ordinary .NET (unit tests), System.Text.Json's reader does the parsing and the browser stays the reference:
  values are coerced as the browser coerces them, map keys follow JavaScript's property order, and JSON is written
  exactly as `JSON.stringify` writes it. The package's tests run the same checks against both.
- Not supported: polymorphism, recursive types, and 64-bit integers beyond 2^53 (JSON numbers are doubles in the
  browser).

Apps that already ship System.Text.Json can pass a `JsonTypeInfo<T>` to the same methods instead.

## Files

```csharp
using BrowserFile? file = await FilePicker.PickAsync(new FilePickOptions { Accept = { ".csv", "text/plain" } });
if (file is not null)
{
    await using Stream stream = file.OpenReadStream();   // seekable; reads Blob slices on demand
}

await FileSaver.SaveAsync("report.csv", bytes);   // save dialog where the browser has one, otherwise a download
await using Stream? output = await FileSaver.OpenWriteAsync("big.bin");   // chunked writes; null if cancelled
```

Picking and the save dialog need a user gesture: call them from a click handler (awaits of a second or two in
between are fine). Files dropped on the page: `BrowserFiles.FromDataTransfer(event.dataTransfer)`; files pasted into it:
see [Pasting files](#pasting-files).
To process a file in a worker, share it and pass the token, a string, to a worker operation; the browser copies the
file into the worker without reading it:

```csharp
using var share = BrowserFiles.Share(file);                      // in the page
var digest = await worker.HashAsync(share.Token);                 // your worker operation

using var received = await BrowserFiles.ReceiveAsync(token, ct);  // in the worker
```

`BrowserFiles.ToJSObject(file)` and `BrowserFiles.FromJSObject(file)` convert to and from the JavaScript `File`, for
JavaScript libraries.

## Clipboard

```csharp
await Clipboard.SetTextAsync("copied");
await Clipboard.SetHtmlAsync("<b>bold</b>", "bold");   // the second argument is what plain-text targets paste
await Clipboard.SetImageAsync(pngBytes);               // PNG only

string text = await Clipboard.GetTextAsync();          // "" when the clipboard holds no text
string? html = await Clipboard.GetHtmlAsync();         // null when it holds no HTML
byte[]? png = await Clipboard.GetImageAsync();         // null when it holds no image
```

Call these from a user gesture, such as a click handler, and be ready for a refusal:

```csharp
public static async Task<string> CopyLinkAsync(IClipboard clipboard, string link)
{
    if (!clipboard.IsSupported) return "Copying is not available here.";
    try
    {
        await clipboard.SetTextAsync(link);
        return "Copied.";
    }
    catch (UnauthorizedAccessException)
    {
        return "The browser did not allow copying.";
    }
}

string message = await CopyLinkAsync(Clipboard.Default, "https://example.com/");
```

- **Gesture.** Use the clipboard first in the handler. After a long await, such as a fetch, the browser may no longer
  count the call as part of the click and refuse it; load the data before the click, or ask for a second one.
- **Reading asks the user.** Chromium asks once for permission. Firefox and Safari show a small Paste button for
  content that came from another site, at each read. A refusal or a dismissed button throws
  `UnauthorizedAccessException`, so prefer one read to several.
- **Where it works.** Only in pages on HTTPS or localhost. Elsewhere, and in workers, `Clipboard.IsSupported` is false
  and the calls throw `PlatformNotSupportedException`. A page in a cross-origin `<iframe>` may also need
  `allow="clipboard-read; clipboard-write"` on the frame.
- **Each write replaces everything.** After `SetImageAsync` the clipboard holds no text. To offer HTML and text
  together, pass both to `SetHtmlAsync`; without its second argument, plain-text targets get the HTML itself, tags
  included.
- **What you read may differ from what was written.** Browsers may sanitize HTML or wrap it in a document, and may
  re-encode images. Clipboard HTML can come from any app: treat it as untrusted input before showing it.
- **Errors.** Bytes that are not a PNG may be refused: Chromium and Firefox throw a `BrowserException`, Safari an
  `UnauthorizedAccessException`. A `CancellationToken` is checked before a call starts; it does not stop a call that is
  waiting for the user.

`FakeClipboard` in NetWasm.Browser.Testing stands in for `Clipboard.Default` in unit tests.

### Pasting files

`Clipboard` handles text, HTML and PNG images, the types every browser reads and writes. A PDF or any other file the user
copied in a file manager arrives with the page's `paste` event instead, with its name and type, and without a prompt.
Pass the event's data to C#:

```js
document.addEventListener("paste", event => app.pasted(event.clipboardData));
```

```csharp
[JSExport("pasted")]
public static async Task PastedAsync(JSObject clipboardData)
{
    // Before any await: the browser empties the data when the event ends. The files themselves stay readable.
    IReadOnlyList<BrowserFile> files = BrowserFiles.FromDataTransfer(clipboardData);
    foreach (BrowserFile file in files)
    {
        using (file)
        {
            if (file.ContentType == "application/pdf")
            {
                byte[] pdf = await file.ReadAllBytesAsync();
                Console.WriteLine($"{file.Name}: {pdf.Length} bytes");
            }
        }
    }
}
```

The type is the browser's guess, usually from the file's extension, so check the content before relying on it. A pasted
screenshot arrives the same way, as a PNG file. A page cannot put a PDF or another file on the clipboard for other apps;
offer it with `FileSaver` instead.

In a NetWasm.UI app, `OnPasteFiles(files => …)` from its `FileEvents` listens on an element for you. The files it passes
are NetWasm.UI's own `BrowserFile`, with the name, size, type and date but no way to read the contents: enough to list or
validate them. To read a pasted file, use the listener above.

## Storage

```csharp
LocalStorage.SetItem("theme", "dark");
string? theme = LocalStorage.GetItem("theme");
LocalStorage.SetItem("settings", settings, AppJson.Default.Settings);

StorageEstimate estimate = await StorageManager.EstimateAsync();
bool persistent = await StorageManager.PersistAsync();
```

A full store throws `BrowserException` with `BrowserError.QuotaExceeded`. Web storage exists only in pages; in a
worker `IsAvailable` is false.

## IndexedDB

Databases of object stores, in pages and workers. The upgrade callback creates the schema, and may move rows:

```csharp
using var db = await IndexedDb.OpenAsync("app", version: 1, async upgrade =>
{
    var notes = upgrade.CreateStore("notes", keyPath: "id");
    notes.CreateIndex("byTag", "tags", multiEntry: true);
    upgrade.CreateStore("cache");   // keys given apart from the values
});

await using (var tx = db.BeginTransaction("notes", IndexedDbMode.ReadWrite))
{
    var notes = tx.Store("notes", AppJson.Default.Note);   // typed values, kept as objects
    await notes.PutAsync(new Note { Id = 1, Title = "first", Tags = ["work"] });
    await foreach (var entry in notes.Index("byTag").ReadAsync(IndexedDbKeyRange.Exactly("work")))
    {
        Console.WriteLine(entry.Value.Title);
    }

    await tx.CommitAsync();   // without it, disposing the transaction rolls it back
}
```

- **One transaction, its own requests.** A transaction stays open while its code awaits only its own requests, loops
  over its cursors included. Awaiting anything else (a fetch, a timer, `Task.Yield`) can let the browser commit it,
  and its next request or `CommitAsync` then throws `BrowserException` with `BrowserError.TransactionInactive`; the
  work before that await is written. Fetch first, then write.
- **Upgrades.** A higher version runs the upgrade callback inside the upgrade's transaction, under the same rule. If
  the callback awaits something else, the browser commits the upgrade part done; `OpenAsync` then closes the connection
  and throws `TransactionInactive` instead of returning a half-upgraded database. A throw aborts the upgrade.
- **Other tabs.** By default a connection closes when another connection upgrades or deletes the database, so one stale
  tab never blocks an upgrade. `IndexedDbOpenOptions.OnVersionChange` and `OnBlocked` let an app handle both itself.
- **Values.** Typed stores (`Store(name, BrowserJsonTypeInfo<T>)` or a System.Text.Json `JsonTypeInfo<T>`) keep each
  value as the object its JSON describes, so key paths and indexes name its JSON properties (`id`, not `Id`, with
  camel case). A `DateTime` property is a string there, so an index over it takes string keys. Untyped stores
  (`Store(name)`) hold text or bytes under keys given apart from the values.
- **Keys** are numbers, dates, strings, binary values or arrays of them (`IndexedDbKey`, compared as IndexedDB compares
  them). A `long` converts explicitly, since keys hold integers exactly only up to 2^53. `IndexedDbKeyRange` has
  `Exactly`, `Between`, `From`, `UpTo` and `StartsWith`.
- **Cursors** (`ReadAsync`) read in batches, and `GetAllAsync` fetches in one request.

## Environment

```csharp
if (BrowserEnvironment.Realm == JavaScriptRealm.Worker) { /* no DOM here */ }

BrowserEnvironment.ColorSchemeChanged += (_, _) => ApplyTheme(BrowserEnvironment.ColorScheme);
BrowserEnvironment.VisibilityChanged += (_, _) => PauseWhenHidden(BrowserEnvironment.IsVisible);

using IMediaQuery wide = BrowserEnvironment.WatchMediaQuery("(min-width: 900px)");
wide.Changed += (_, _) => Relayout(wide.Matches);
```

Also: `IsOnline`, `PrefersReducedMotion`, `DevicePixelRatio` and `Languages`, each with a change event.

## Your own bindings

The plumbing the package uses is public in `NetWasm.Browser.Interop`, for `[JSImport]` bindings of your own:
`BrowserResult` (errors that keep their JavaScript name and message), `BrowserAbortSignal` (a `CancellationToken`
as an `AbortSignal`) and `BrowserHandle` (a JavaScript object kept alive for C#). The JavaScript side is documented
at the top of the package's `build/js/shared.mjs`.

NetWasm-authored, MIT licensed. See the repository's `UPSTREAM_PROVENANCE.md`.
