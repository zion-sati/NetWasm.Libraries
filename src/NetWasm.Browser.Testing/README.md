# NetWasm.Browser.Testing

Fakes for [NetWasm.Browser](https://www.nuget.org/packages/NetWasm.Browser)'s interfaces, for unit tests on ordinary
.NET: code under test takes `IFetchClient`, `IClipboard`, `IKeyValueStorage`, `IStorageManager`, `IBrowserEnvironment`,
`IFilePicker`, `IFileSaver` or `IIndexedDb`, the app passes the browser implementations (`Fetch.Default`, …) and tests pass these.

```csharp
var fetch = new FakeFetchClient();
fetch.Map("GET", "/api/items", _ => FakeFetchClient.Json("[{\"name\":\"x\"}]"));
var items = await fetch.GetFromJsonAsync("/api/items", AppJson.Default.ItemArray);
Assert.Single(fetch.Requests);

var environment = new FakeBrowserEnvironment();
environment.ColorScheme = ColorScheme.Dark;   // raises ColorSchemeChanged
```

`FakeClipboard` keeps text, HTML and an image in memory. As in a browser, each write replaces all three. Set `Text`, `Html`
or `Image` to choose what the code under test reads, `DenyAccess` to make every call throw `UnauthorizedAccessException`
as a browser that refuses, and `IsSupported = false` to act as a worker or a page without HTTPS:

```csharp
var clipboard = new FakeClipboard();
await CopyLinkAsync(clipboard, "https://example.com/");
Assert.Equal("https://example.com/", clipboard.Text);

clipboard.DenyAccess = true;
Assert.Equal("The browser did not allow copying.", await CopyLinkAsync(clipboard, "https://example.com/"));
```

`FakeIndexedDb` keeps databases in memory with IndexedDB's versions and upgrades, key order, key paths, key generators,
unique and multi-entry indexes, cursors and rollback. Its requests complete at once. A fake transaction ends, as a
browser's does when its code awaits something else, when the same flow calls another fake's asynchronous member (a
fetch, a clipboard call, opening a database), or when the test calls `FakeIndexedDb.EndTurn()`. Its next request then
throws `TransactionInactive`. Awaiting a timer or `Task.Yield` is not detected; call `EndTurn()` to model one. Typed
stores over browser JSON need JavaScript in a NetWasm test run; a System.Text.Json `JsonTypeInfo<T>` works in both.

NetWasm-authored, MIT licensed.
