// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using NetWasm.Browser;
using NetWasm.Browser.Testing;
using TUnit.Assertions;
using TUnit.Core;

namespace NetWasm.Browser.Tests;

public sealed class Note
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string[] Tags { get; set; } = Array.Empty<string>();
}

[BrowserJsonOptions(PropertyNaming = BrowserJsonNaming.CamelCase)]
[BrowserJsonSerializable(typeof(Note))]
internal sealed partial class IndexedDbJson;

// The fake's tests use System.Text.Json values, which need no JavaScript, so they run on the NetWasm lane too.
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Note))]
internal sealed partial class IndexedDbStj : JsonSerializerContext;

public sealed class IndexedDbKeyTests
{
    [Test]
    public async Task KeysSortAsIndexedDbDoes()
    {
        var keys = new IndexedDbKey[]
        {
            IndexedDbKey.Array(1, "a"), new byte[] { 2 }, new byte[] { 1, 255 }, "b", "a", "",
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), 3.5, -1, IndexedDbKey.Array(1), IndexedDbKey.Array(),
        };
        var sorted = keys.OrderBy(k => k).Select(k => k.Kind + ":" + k).ToList();
        await Assert.That(string.Join(" ", sorted)).IsEqualTo(
            "Number:-1 Number:3.5 Date:2026-01-01T00:00:00.0000000+00:00 String: String:a String:b Binary:Af8= Binary:Ag== " +
            "Array:[] Array:[1] Array:[1, a]");
    }

    [Test]
    public async Task KeysCompareEqualAsIndexedDbDoes()
    {
        await Assert.That(IndexedDbKey.FromNumber(0.0) == IndexedDbKey.FromNumber(-0.0)).IsTrue();
        await Assert.That(IndexedDbKey.FromNumber(0.0).GetHashCode()).IsEqualTo(IndexedDbKey.FromNumber(-0.0).GetHashCode());
        await Assert.That((IndexedDbKey)new byte[] { 1, 2 } == new byte[] { 1, 2 }).IsTrue();
        await Assert.That(IndexedDbKey.Array(1, "x") == IndexedDbKey.Array(1, "x")).IsTrue();
        await Assert.That((IndexedDbKey)1 == "1").IsFalse();
        await Assert.That(default(IndexedDbKey) == default(IndexedDbKey)).IsTrue();
        Expect.Throws<ArgumentException>(() => IndexedDbKey.FromNumber(double.NaN));
        Expect.Throws<ArgumentException>(() => default(IndexedDbKey).CompareTo(1));
        Expect.Throws<ArgumentException>(() => IndexedDbKey.Array(1, default));
        Expect.Throws<ArgumentOutOfRangeException>(() => _ = (IndexedDbKey)(1L << 54));
        await Assert.That(((IndexedDbKey)9007199254740991L).AsNumber()).IsEqualTo(9007199254740991d);
        Expect.Throws<InvalidOperationException>(() => ((IndexedDbKey)"a").AsNumber());
    }

    [Test]
    public async Task DatesKeepMillisecondsAndTakeUnspecifiedAsUtc()
    {
        var local = new DateTime(2026, 3, 4, 5, 6, 7, 891, DateTimeKind.Unspecified).AddTicks(1234);
        await Assert.That(((IndexedDbKey)local).AsDate()).IsEqualTo(new DateTimeOffset(2026, 3, 4, 5, 6, 7, 891, TimeSpan.Zero));
    }

    [Test]
    public async Task KeysRoundTripTheFormTheyCrossIn()
    {
        var keys = new IndexedDbKey[]
        {
            42, -0.5, double.PositiveInfinity, "", "a:12:b", "héllo € 😀", new byte[] { 0, 1, 254, 255 },
            new DateTimeOffset(1969, 12, 31, 23, 59, 59, 1, TimeSpan.Zero),
            IndexedDbKey.Array(IndexedDbKey.Array("x", 1), new byte[] { 7 }, IndexedDbKey.Array()),
        };
        foreach (var key in keys)
        {
            var numbers = new List<double>();
            var text = key.Encode(numbers);
            var position = 0;
            var index = 0;
            var decoded = IndexedDbKey.Decode(text, numbers.ToArray(), ref position, ref index);
            await Assert.That(decoded == key && decoded.Kind == key.Kind).IsTrue();
            await Assert.That(position).IsEqualTo(text.Length);
        }
    }

    [Test]
    public async Task RangesIncludeTheirBounds()
    {
        var between = IndexedDbKeyRange.Between(2, 5, excludeUpper: true);
        await Assert.That(between.Includes(2) && between.Includes(4.9) && !between.Includes(5) && !between.Includes("3")).IsTrue();
        await Assert.That(IndexedDbKeyRange.Exactly("a").Includes("a") && !IndexedDbKeyRange.Exactly("a").Includes("ab")).IsTrue();
        await Assert.That(IndexedDbKeyRange.From(3, exclusive: true).Includes(3)).IsFalse();
        await Assert.That(IndexedDbKeyRange.UpTo(3).Includes(-100) && !IndexedDbKeyRange.UpTo(3).Includes("a")).IsTrue();
        var prefix = IndexedDbKeyRange.StartsWith("ab");
        await Assert.That(prefix.Includes("ab") && prefix.Includes("abz") && !prefix.Includes("ac") && !prefix.Includes("a")).IsTrue();
        Expect.Throws<ArgumentException>(() => IndexedDbKeyRange.Between(5, 2));
        Expect.Throws<ArgumentException>(() => IndexedDbKeyRange.Between(2, 2, excludeLower: true));
    }
}

public sealed class FakeIndexedDbTests
{
    private static readonly JsonTypeInfo<Note> NoteJson = IndexedDbStj.Default.Note;

    private static Task<IIndexedDbDatabase> OpenNotes(IIndexedDb db, string name = "notes") => db.OpenAsync(name, 1, async u =>
    {
        var notes = u.CreateStore("notes", keyPath: "id");
        notes.CreateIndex("byTitle", "title", unique: true);
        notes.CreateIndex("byTag", "tags", multiEntry: true);
        u.CreateStore("files");
        u.CreateStore("log", autoIncrement: true);
        var store = u.Store("notes", NoteJson);
        await store.PutAsync(new Note { Id = 1, Title = "one", Tags = new[] { "a" } });
        await store.PutAsync(new Note { Id = 2, Title = "two", Tags = new[] { "a", "b" } });
        await store.PutAsync(new Note { Id = 3, Title = "three", Tags = new[] { "b" } });
    });

    [Test]
    public async Task UpgradesCreateTheSchemaAndReadsFollowIndexedDb()
    {
        var fake = new FakeIndexedDb();
        using var db = await OpenNotes(fake);
        await Assert.That(db.Version).IsEqualTo(1);
        await Assert.That(string.Join(",", db.StoreNames)).IsEqualTo("files,log,notes");
        await using var tx = db.BeginTransaction("notes");
        var notes = tx.Store("notes", NoteJson);
        await Assert.That((await notes.GetAsync(2))!.Title).IsEqualTo("two");
        await Assert.That(await notes.GetAsync(9)).IsNull();
        await Assert.That((await notes.GetAllAsync(IndexedDbKeyRange.From(2))).Select(n => n.Id)).IsEquivalentTo(new[] { 2, 3 });
        await Assert.That((await notes.GetAllAsync(limit: 1)).Single().Id).IsEqualTo(1);
        await Assert.That((await notes.Index("byTitle").GetAsync("three"))!.Id).IsEqualTo(3);
        await Assert.That(await notes.Index("byTag").CountAsync(IndexedDbKeyRange.Exactly("b"))).IsEqualTo(2);
        var read = new List<string>();
        await foreach (var entry in notes.Index("byTag").ReadAsync(order: IndexedDbOrder.Descending))
        {
            read.Add(entry.Key.AsString() + entry.PrimaryKey.AsNumber());
        }

        await Assert.That(string.Join(",", read)).IsEqualTo("b3,b2,a2,a1");
        var distinct = new List<string>();
        await foreach (var entry in notes.Index("byTag").ReadAsync(order: IndexedDbOrder.DescendingDistinct))
        {
            distinct.Add(entry.Key.AsString() + entry.PrimaryKey.AsNumber());
        }

        await Assert.That(string.Join(",", distinct)).IsEqualTo("b2,a1");
    }

    [Test]
    public async Task DisposingWithoutCommittingRollsBack()
    {
        using var db = await OpenNotes(new FakeIndexedDb());
        await using (var tx = db.BeginTransaction("notes", IndexedDbMode.ReadWrite))
        {
            await tx.Store("notes", NoteJson).DeleteAsync(1);
            await tx.Store("notes", NoteJson).PutAsync(new Note { Id = 4, Title = "four" });
        }

        try
        {
            await using var tx = db.BeginTransaction("notes", IndexedDbMode.ReadWrite);
            await tx.Store("notes", NoteJson).ClearAsync();
            throw new InvalidOperationException("abandon");
        }
        catch (InvalidOperationException)
        {
        }

        await using (var tx = db.BeginTransaction("notes", IndexedDbMode.ReadWrite))
        {
            await tx.Store("notes", NoteJson).PutAsync(new Note { Id = 5, Title = "five" });
            await tx.CommitAsync();
        }

        await using var check = db.BeginTransaction("notes");
        var ids = (await check.Store("notes", NoteJson).GetAllKeysAsync()).Select(k => k.AsNumber());
        await Assert.That(ids).IsEquivalentTo(new double[] { 1, 2, 3, 5 });
    }

    [Test]
    public async Task AnotherFakesCallEndsTheTransactionAsAForeignAwaitDoes()
    {
        using var db = await OpenNotes(new FakeIndexedDb());
        var clipboard = new FakeClipboard();
        await using (var tx = db.BeginTransaction("notes", IndexedDbMode.ReadWrite))
        {
            var notes = tx.Store("notes", NoteJson);
            await notes.PutAsync(new Note { Id = 10, Title = "kept" });
            await clipboard.SetTextAsync("x");
            var e = await Expect.Throws<BrowserException>(() => notes.PutAsync(new Note { Id = 11, Title = "lost" }));
            await Assert.That(e.Error).IsEqualTo(BrowserError.TransactionInactive);
        }

        await using (var tx = db.BeginTransaction("notes", IndexedDbMode.ReadWrite))
        {
            var notes = tx.Store("notes", NoteJson);
            await notes.PutAsync(new Note { Id = 12, Title = "kept too" });
            FakeIndexedDb.EndTurn();
            await Expect.Throws<BrowserException>(() => notes.DeleteAsync(12));
            await Assert.That((await Expect.Throws<BrowserException>(() => tx.CommitAsync())).Error).IsEqualTo(BrowserError.TransactionInactive);
        }

        await using var check = db.BeginTransaction("notes");
        var notesNow = check.Store("notes", NoteJson);
        await Assert.That(await notesNow.GetAsync(10) is not null && await notesNow.GetAsync(11) is null && await notesNow.GetAsync(12) is not null).IsTrue();
    }

    [Test]
    public async Task FailedRequestsThrowWhatTheBrowserThrows()
    {
        using var db = await OpenNotes(new FakeIndexedDb());
        await using (var tx = db.BeginTransaction(new[] { "notes", "log", "files" }, IndexedDbMode.ReadWrite))
        {
            var notes = tx.Store("notes", NoteJson);
            await Assert.That((await Expect.Throws<BrowserException>(() => notes.AddAsync(new Note { Id = 1 }))).Error).IsEqualTo(BrowserError.Constraint);
            await Assert.That((await Expect.Throws<BrowserException>(() => notes.PutAsync(new Note { Id = 9, Title = "one" }))).Error).IsEqualTo(BrowserError.Constraint);
            await Assert.That((await Expect.Throws<BrowserException>(() => notes.PutAsync(7, new Note { Id = 7 }))).Error).IsEqualTo(BrowserError.Data);
            var log = tx.Store("log");
            await Assert.That((await log.AddAsync("a")).AsNumber()).IsEqualTo(1);
            await log.PutAsync(10, "b");
            await Assert.That((await log.AddAsync("c")).AsNumber()).IsEqualTo(11);
            var files = tx.Store("files");
            await files.PutAsync("t", "text");
            await files.PutAsync("b", new byte[] { 1, 2 });
            await Assert.That(await files.GetStringAsync("t")).IsEqualTo("text");
            await Assert.That((await files.GetBytesAsync("b"))!.Length).IsEqualTo(2);
            await Assert.That((await Expect.Throws<BrowserException>(() => files.GetStringAsync("b"))).Error).IsEqualTo(BrowserError.Data);
            await Assert.That((await Expect.Throws<BrowserException>(() => files.AddAsync("no generator"))).Error).IsEqualTo(BrowserError.Data);
            await notes.PutAsync(new Note { Id = 20, Title = "after errors" });
            await tx.CommitAsync();
        }

        await using var readOnly = db.BeginTransaction("notes");
        await Assert.That((await Expect.Throws<BrowserException>(() => readOnly.Store("notes", NoteJson).PutAsync(new Note { Id = 30 }))).Error)
            .IsEqualTo(BrowserError.ReadOnly);
        await Assert.That((await readOnly.Store("notes", NoteJson).GetAsync(20))!.Title).IsEqualTo("after errors");
        Expect.Throws<BrowserException>(() => db.BeginTransaction("missing"));
    }

    [Test]
    public async Task VersionsUpgradeCloseOldConnectionsAndRollBackFailedUpgrades()
    {
        var fake = new FakeIndexedDb();
        var v1 = await OpenNotes(fake);
        var versionChanges = 0;
        var blocked = 0;
        var held = await fake.OpenAsync("notes", 1, options: new IndexedDbOpenOptions { OnVersionChange = _ => versionChanges++ });
        using (var v2 = await fake.OpenAsync("notes", 2, u =>
        {
            u.Schema("notes").DeleteIndex("byTag");
            return Task.CompletedTask;
        }, new IndexedDbOpenOptions { OnBlocked = () => { blocked++; held.Dispose(); } }))
        {
            await Assert.That(v1.IsClosed && held.IsClosed && versionChanges == 1 && blocked == 1 && v2.Version == 2).IsTrue();
        }

        await Expect.Throws<InvalidOperationException>(() => fake.OpenAsync("notes", 3, u =>
        {
            u.DeleteStore("notes");
            throw new InvalidOperationException("no");
        }));
        await Assert.That((await Expect.Throws<BrowserException>(() => fake.OpenAsync("notes", 1))).Error).IsEqualTo(BrowserError.Version);
        using (var again = await fake.OpenAsync("notes", 2))
        {
            await Assert.That(again.StoreNames.Contains("notes")).IsTrue();
        }

        var clipboard = new FakeClipboard();
        var early = await Expect.Throws<BrowserException>(() => fake.OpenAsync("notes", 3, async u =>
        {
            u.CreateStore("partial");
            await clipboard.SetTextAsync("x");
            u.CreateStore("never");
        }));
        await Assert.That(early.Error).IsEqualTo(BrowserError.TransactionInactive);
        using (var v3 = await fake.OpenAsync("notes", 3))
        {
            await Assert.That(v3.StoreNames.Contains("partial") && !v3.StoreNames.Contains("never")).IsTrue();
        }

        await fake.DeleteDatabaseAsync("notes");
        await Assert.That((await fake.GetDatabaseNamesAsync()).Count).IsEqualTo(0);
    }

#if !NETWASM
    // Browser JSON values need JavaScript on the NetWasm lane; the desktop lane runs its System.Text.Json backend.
    [Test]
    public async Task BrowserJsonValuesKeepTheirKeyPathAndIndexes()
    {
        var fake = new FakeIndexedDb();
        using var db = await fake.OpenAsync("bj", 1, async u =>
        {
            u.CreateStore("notes", keyPath: "id").CreateIndex("byTitle", "title");
            await u.Store("notes", IndexedDbJson.Default.Note).PutAsync(new Note { Id = 7, Title = "seven" });
        });
        await using var tx = db.BeginTransaction("notes");
        var notes = tx.Store("notes", IndexedDbJson.Default.Note);
        await Assert.That((await notes.GetAsync(7))!.Title).IsEqualTo("seven");
        await Assert.That((await notes.Index("byTitle").GetAsync("seven"))!.Id).IsEqualTo(7);
    }
#endif
}
