// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.Browser;
using NetWasm.Browser.Interop;

public sealed class Todo
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public bool Done { get; set; }
    public string[] Tags { get; set; } = Array.Empty<string>();
}

[BrowserJsonOptions(PropertyNaming = BrowserJsonNaming.CamelCase)]
[BrowserJsonSerializable(typeof(Todo))]
public partial class SuiteBrowserJson
{
}

/// <summary>IndexedDB in pages and workers.</summary>
internal static class IndexedDbChecks
{
    public static async Task Run(Checks c)
    {
        c.True(IndexedDb.IsSupported, "IndexedDB here");
        var todoJson = SuiteBrowserJson.Default.Todo;
        var name = "suite-" + BrowserEnvironment.Realm;
        await IndexedDb.DeleteDatabaseAsync(name);

        var upgrades = 0;
        using (var db = await IndexedDb.OpenAsync(name, 1, async u =>
        {
            upgrades++;
            c.True(u.OldVersion == 0 && u.NewVersion == 1, "upgrade versions");
            var schema = u.CreateStore("todos", keyPath: "id");
            schema.CreateIndex("byTitle", "title", unique: true);
            schema.CreateIndex("byTag", "tags", multiEntry: true);
            u.CreateStore("blobs");
            u.CreateStore("log", autoIncrement: true);
            c.True(schema.KeyPath == "id" && !schema.AutoIncrement && schema.IndexNames.Count == 2, "schema");
            c.True(u.StoreNames.Count == 3, "stores during the upgrade");
            var seed = u.Store("todos", todoJson);
            for (var i = 1; i <= 3; i++)
            {
                await seed.PutAsync(new Todo { Id = i, Title = "t" + i, Tags = i == 2 ? new[] { "x", "y" } : new[] { "x" } });
            }
        }))
        {
            c.True(upgrades == 1 && db.Version == 1 && db.StoreNames.Count == 3 && !db.IsClosed, "opened at version 1");
            await ReadChecks(c, db, todoJson);
            await WriteChecks(c, db, todoJson);
            await RawChecks(c, db);
            await TransactionEndChecks(c, db, todoJson);
        }

        await UpgradeChecks(c, name, todoJson);
        c.True((await IndexedDb.GetDatabaseNamesAsync()).Contains(name), "database names");
        await IndexedDb.DeleteDatabaseAsync(name);
        c.True(!(await IndexedDb.GetDatabaseNamesAsync()).Contains(name), "deleted");
        c.True(CoreChecks.LiveCounts() == "0,0", "no slots or handles left: " + CoreChecks.LiveCounts());
    }

    private static async Task ReadChecks(Checks c, IIndexedDbDatabase db, BrowserJsonTypeInfo<Todo> todoJson)
    {
        await using var tx = db.BeginTransaction("todos");
        var todos = tx.Store("todos", todoJson);
        var two = await todos.GetAsync(2);
        c.True(two is { Title: "t2", Tags.Length: 2 }, "get by key");
        c.True(await todos.GetAsync(99) is null, "absent key");
        var all = await todos.GetAllAsync();
        c.True(all.Count == 3 && all[0].Id == 1 && all[2].Id == 3, "get all in key order");
        c.True((await todos.GetAllAsync(IndexedDbKeyRange.From(2), limit: 1)).Single().Id == 2, "range and limit");
        c.True(await todos.CountAsync() == 3 && await todos.CountAsync(IndexedDbKeyRange.UpTo(2, exclusive: true)) == 1, "count");
        c.True((await todos.Index("byTitle").GetAsync("t3"))?.Id == 3, "index get");
        c.True(await todos.Index("byTag").CountAsync(IndexedDbKeyRange.Exactly("x")) == 3, "multi-entry index");
        var keys = await todos.GetAllKeysAsync();
        c.True(keys.Count == 3 && keys[0] == 1 && keys[2] == 3, "keys");
        var seen = new List<int>();
        await foreach (var entry in todos.ReadAsync(order: IndexedDbOrder.Descending))
        {
            seen.Add(entry.Value.Id);
        }

        c.True(string.Join(",", seen) == "3,2,1", "cursor descending: " + string.Join(",", seen));
        var tagged = new List<string>();
        await foreach (var entry in todos.Index("byTag").ReadAsync(IndexedDbKeyRange.Exactly("y")))
        {
            tagged.Add(entry.Key.AsString() + ":" + entry.PrimaryKey.AsNumber());
        }

        c.True(string.Join(",", tagged) == "y:2", "index cursor keys: " + string.Join(",", tagged));
        await tx.CommitAsync();
    }

    private static async Task WriteChecks(Checks c, IIndexedDbDatabase db, BrowserJsonTypeInfo<Todo> todoJson)
    {
        // Awaited requests stay in one transaction, a cursor reads across batches while its loop awaits writes.
        await using (var tx = db.BeginTransaction(new[] { "todos", "log" }, IndexedDbMode.ReadWrite))
        {
            var todos = tx.Store("todos", todoJson);
            var log = tx.Store("log");
            for (var i = 4; i <= 150; i++)
            {
                await todos.PutAsync(new Todo { Id = i, Title = "t" + i, Tags = new[] { "bulk" } });
            }

            var copied = 0;
            await foreach (var entry in todos.ReadAsync(IndexedDbKeyRange.Between(4, 150)))
            {
                await log.AddAsync("copied " + entry.Value.Id);
                copied++;
            }

            c.True(copied == 147, "a cursor across batches, awaiting writes: " + copied);
            var key = await log.AddAsync("last");
            c.True(key.Kind == IndexedDbKeyKind.Number && key.AsNumber() == 148, "generated key: " + key);
            await tx.CommitAsync();
        }

        // Disposing without committing rolls back, and so does an exception.
        await using (var tx = db.BeginTransaction("todos", IndexedDbMode.ReadWrite))
        {
            await tx.Store("todos", todoJson).DeleteAsync(1);
        }

        try
        {
            await using var tx = db.BeginTransaction("todos", IndexedDbMode.ReadWrite);
            await tx.Store("todos", todoJson).DeleteAsync(2);
            throw new InvalidOperationException("abandon");
        }
        catch (InvalidOperationException)
        {
        }

        await using (var tx = db.BeginTransaction("todos"))
        {
            var todos = tx.Store("todos", todoJson);
            c.True(await todos.GetAsync(1) is not null, "dispose without commit rolls back");
            c.True(await todos.GetAsync(2) is not null, "an exception rolls back");
        }

        // A failed request throws and leaves the transaction usable.
        await using (var tx = db.BeginTransaction("todos", IndexedDbMode.ReadWrite))
        {
            var todos = tx.Store("todos", todoJson);
            await c.ThrowsAsync<BrowserException>(() => todos.AddAsync(new Todo { Id = 1, Title = "dup" }), "add an existing key",
                e => e.Error == BrowserError.Constraint);
            await c.ThrowsAsync<BrowserException>(() => todos.PutAsync(new Todo { Id = 900, Title = "t3" }), "unique index",
                e => e.Error == BrowserError.Constraint);
            await todos.PutAsync(new Todo { Id = 901, Title = "after" });
            await tx.CommitAsync();
        }

        await using (var tx = db.BeginTransaction("todos"))
        {
            var todos = tx.Store("todos", todoJson);
            c.True((await todos.GetAsync(901))?.Title == "after", "the transaction went on after a failed request");
            await c.ThrowsAsync<BrowserException>(() => todos.PutAsync(new Todo { Id = 902 }), "a write in a read-only transaction",
                e => e.Error == BrowserError.ReadOnly);
        }

        // System.Text.Json values, keyed apart from them.
        await using (var tx = db.BeginTransaction("blobs", IndexedDbMode.ReadWrite))
        {
            var items = tx.Store("blobs", SuiteJson.Default.Item);
            await items.PutAsync("item", new Item { Name = "n", Count = 4 });
            var item = await items.GetAsync("item");
            c.True(item is { Name: "n", Count: 4 }, "System.Text.Json values");
            await items.DeleteAsync("item");
            await tx.CommitAsync();
        }
    }

    private static async Task RawChecks(Checks c, IIndexedDbDatabase db)
    {
        var date = new DateTimeOffset(2026, 1, 2, 3, 4, 5, 6, TimeSpan.Zero);
        await using var tx = db.BeginTransaction("blobs", IndexedDbMode.ReadWrite);
        var blobs = tx.Store("blobs");
        await blobs.PutAsync("text", "héllo");
        await blobs.PutAsync(new byte[] { 1, 2 }, new byte[] { 9, 8, 7 });
        await blobs.PutAsync(IndexedDbKey.Array(1, "a"), "array key");
        await blobs.PutAsync(date, "date key");
        await blobs.PutAsync(2.5, "number key");
        c.True(await blobs.GetStringAsync("text") == "héllo", "text value");
        var bytes = await blobs.GetBytesAsync(new byte[] { 1, 2 });
        c.True(bytes is { Length: 3 } && bytes[0] == 9 && bytes[2] == 7, "bytes value");
        c.True(await blobs.GetStringAsync("missing") is null && await blobs.GetBytesAsync("missing") is null, "absent values");
        await c.ThrowsAsync<BrowserException>(() => blobs.GetBytesAsync("text"), "text read as bytes", e => e.Error == BrowserError.Data);
        var keys = await blobs.GetAllKeysAsync();
        c.True(keys.Count == 5 && keys[0].Kind == IndexedDbKeyKind.Number && keys[1].Kind == IndexedDbKeyKind.Date
            && keys[2].Kind == IndexedDbKeyKind.String && keys[3].Kind == IndexedDbKeyKind.Binary && keys[4].Kind == IndexedDbKeyKind.Array,
            "keys of every kind, in IndexedDB's order");
        c.True(keys[1].AsDate() == date && keys[3].AsBinary().SequenceEqual(new byte[] { 1, 2 })
            && keys[4].AsArray()[0].AsNumber() == 1 && keys[4].AsArray()[1].AsString() == "a", "keys round trip");
        c.True(keys.SequenceEqual(keys.OrderBy(k => k)), "IndexedDbKey sorts as the browser does");
        await blobs.DeleteAsync(IndexedDbKeyRange.UpTo(date));
        c.True(await blobs.CountAsync() == 3, "delete a range");
        await blobs.ClearAsync();
        c.True(await blobs.CountAsync() == 0, "clear");
        await tx.CommitAsync();
    }

    private static async Task TransactionEndChecks(Checks c, IIndexedDbDatabase db, BrowserJsonTypeInfo<Todo> todoJson)
    {
        // Awaiting something else ends the transaction; its next request says so.
        await using (var tx = db.BeginTransaction("todos", IndexedDbMode.ReadWrite))
        {
            var todos = tx.Store("todos", todoJson);
            await todos.PutAsync(new Todo { Id = 500, Title = "kept" });
            await Task.Delay(1);
            await c.ThrowsAsync<BrowserException>(() => todos.PutAsync(new Todo { Id = 501, Title = "lost" }), "a request after a foreign await",
                e => e.Error == BrowserError.TransactionInactive && e.Message.Contains("awaits something other"));
        }

        // Committing after a foreign await throws too, although the work before it is written.
        await using (var tx = db.BeginTransaction("todos", IndexedDbMode.ReadWrite))
        {
            await tx.Store("todos", todoJson).PutAsync(new Todo { Id = 502, Title = "written" });
            await Task.Delay(1);
            await c.ThrowsAsync<BrowserException>(() => tx.CommitAsync(), "commit after a foreign await", e => e.Error == BrowserError.TransactionInactive);
        }

        // The same when the code resumes before the browser has finished committing on its own: a zero-millisecond
        // timer resumes in the browser's next task, ahead of the transaction's complete event, while the transaction
        // refuses commit() but has not finished.
        await using (var tx = db.BeginTransaction("todos", IndexedDbMode.ReadWrite))
        {
            await tx.Store("todos", todoJson).PutAsync(new Todo { Id = 503, Title = "next task" });
            BrowserResult.TakeInt32(await CoreChecks.Slow(0, 0));
            await c.ThrowsAsync<BrowserException>(() => tx.CommitAsync(), "commit after a foreign await, before the browser's commit completes",
                e => e.Error == BrowserError.TransactionInactive);
        }

        // Cancelling the token aborts the transaction.
        using (var cancel = new CancellationTokenSource())
        {
            await using var tx = db.BeginTransaction("todos", IndexedDbMode.ReadWrite, cancel.Token);
            await tx.Store("todos", todoJson).PutAsync(new Todo { Id = 600, Title = "cancelled" });
            cancel.Cancel();
            await c.ThrowsAsync<OperationCanceledException>(() => tx.CommitAsync(), "a cancelled transaction does not commit");
        }

        await using (var tx = db.BeginTransaction("todos"))
        {
            var todos = tx.Store("todos", todoJson);
            c.True(await todos.GetAsync(500) is not null && await todos.GetAsync(501) is null && await todos.GetAsync(502) is not null
                && await todos.GetAsync(503) is not null, "the work before the foreign await committed");
            c.True(await todos.GetAsync(600) is null, "the cancelled write is gone");
        }
    }

    private static async Task UpgradeChecks(Checks c, string name, BrowserJsonTypeInfo<Todo> todoJson)
    {
        // An upgrade migrates rows with await foreach; the old connection closes for it by default.
        using (var v1 = await IndexedDb.OpenAsync(name, 1))
        {
            using var v2 = await IndexedDb.OpenAsync(name, 2, async u =>
            {
                c.True(u.OldVersion == 1, "upgrade from version 1");
                u.CreateStore("archive", keyPath: "id");
                var from = u.Store("todos", todoJson);
                var to = u.Store("archive", todoJson);
                await foreach (var entry in from.ReadAsync(IndexedDbKeyRange.UpTo(10)))
                {
                    await to.PutAsync(entry.Value);
                }

                u.Schema("todos").DeleteIndex("byTag");
            });
            c.True(v1.IsClosed, "the old connection closed for the upgrade");
            await using var tx = v2.BeginTransaction("archive");
            c.True(await tx.Store("archive", todoJson).CountAsync() == 10, "rows migrated in the upgrade");
        }

        // An upgrade that awaits something else fails by name, and its partial work stays, as in the browser.
        await c.ThrowsAsync<BrowserException>(() => IndexedDb.OpenAsync(name, 3, async u =>
        {
            u.CreateStore("partial");
            await Task.Delay(1);
            u.CreateStore("never");
        }), "an upgrade that awaits something else", e => e.Error == BrowserError.TransactionInactive);

        // A throwing upgrade is rethrown and changes nothing.
        await c.ThrowsAsync<InvalidOperationException>(() => IndexedDb.OpenAsync(name, 4, _ => throw new InvalidOperationException("no")),
            "a throwing upgrade");
        using (var v3 = await IndexedDb.OpenAsync(name, 3))
        {
            c.True(v3.Version == 3 && v3.StoreNames.Contains("partial") && !v3.StoreNames.Contains("never"), "after the failed upgrades");
        }

        await c.ThrowsAsync<BrowserException>(() => IndexedDb.OpenAsync(name, 2), "a lower version", e => e.Error == BrowserError.Version);

        // With a version-change handler, the connection stays open and the next open waits for it.
        var versionChanges = 0;
        var blocked = 0;
        IIndexedDbDatabase? held = null;
        held = await IndexedDb.OpenAsync(name, 3, options: new IndexedDbOpenOptions { OnVersionChange = _ => versionChanges++ });
        using (var v4 = await IndexedDb.OpenAsync(name, 4, options: new IndexedDbOpenOptions { OnBlocked = () => { blocked++; held.Dispose(); } }))
        {
            c.True(versionChanges == 1 && blocked >= 1 && v4.Version == 4, $"blocked until the old connection closed ({versionChanges}, {blocked})");
        }

        held.Dispose();
    }
}
