// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace NetWasm.Browser.Testing;

/// <summary>The browser's event-loop turns, as the fakes model them, per async flow. A fake IndexedDB transaction
/// belongs to the turn it started in; any other fake's asynchronous member (a fetch, a clipboard read) ends the turn,
/// as awaiting a real browser API does.</summary>
internal static class FakeTurn
{
    private static readonly AsyncLocal<Counter?> Current = new();

    /// <summary>This flow's turn counter, created on first use.</summary>
    public static Counter Enter() => Current.Value ??= new Counter();

    /// <summary>Ends this flow's turn.</summary>
    public static void Advance()
    {
        if (Current.Value is { } counter)
        {
            counter.Value++;
        }
    }

    internal sealed class Counter
    {
        public long Value;
    }
}

/// <summary>An <see cref="IIndexedDb"/> in memory: databases, versions and upgrades, stores with key paths and key
/// generators, indexes (unique and multi-entry), IndexedDB's key order, cursors and transactions that roll back.</summary>
/// <remarks>
/// <para>Requests complete at once. A transaction ends, committing what it did, as a browser's does when its code
/// awaits something other than its own requests, modelled as: the same async flow calls another NetWasm.Browser
/// fake's asynchronous member (a fetch, a clipboard or file call, opening a database), or calls
/// <see cref="EndTurn"/>. Its next request then throws <see cref="BrowserException"/> with
/// <see cref="BrowserError.TransactionInactive"/>, as in a browser. Awaiting a timer (<c>Task.Delay</c>) or
/// <c>Task.Yield</c> is not detected; call <see cref="EndTurn"/> where a test needs that.</para>
/// <para>Transactions do not wait for each other, and values are kept as the JSON the type information writes, so a
/// typed store sees what the browser would store.</para>
/// </remarks>
public sealed class FakeIndexedDb : IIndexedDb
{
    private readonly Dictionary<string, FakeDatabase> databases = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public bool IsSupported { get; set; } = true;

    /// <summary>Ends the current turn for this async flow, as returning to the browser's event loop does: open fake
    /// transactions commit, and their next request throws.</summary>
    public static void EndTurn() => FakeTurn.Advance();

    /// <inheritdoc/>
    public async Task<IIndexedDbDatabase> OpenAsync(string name, int version, Func<IIndexedDbUpgrade, Task>? upgrade = null,
        IndexedDbOpenOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (name is null) throw new ArgumentNullException(nameof(name));
        if (version < 1) throw new ArgumentOutOfRangeException(nameof(version), "A database version is 1 or more.");
        Check(cancellationToken);
        FakeTurn.Advance();
        if (!databases.TryGetValue(name, out var database))
        {
            database = new FakeDatabase(name);
            databases[name] = database;
        }

        if (version < database.Version)
        {
            throw new BrowserException(BrowserError.Version,
                "The database '" + name + "' is at version " + database.Version + ", above the requested " + version + ".");
        }

        if (version > database.Version)
        {
            await database.GiveWayAsync(options?.OnBlocked, cancellationToken).ConfigureAwait(false);
            await UpgradeAsync(database, version, upgrade).ConfigureAwait(false);
        }

        var connection = new FakeConnection(database, options);
        database.Connections.Add(connection);
        return connection;
    }

    /// <inheritdoc/>
    public async Task DeleteDatabaseAsync(string name, CancellationToken cancellationToken = default)
    {
        if (name is null) throw new ArgumentNullException(nameof(name));
        Check(cancellationToken);
        FakeTurn.Advance();
        if (databases.TryGetValue(name, out var database))
        {
            await database.GiveWayAsync(null, cancellationToken).ConfigureAwait(false);
            databases.Remove(name);
        }
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<string>> GetDatabaseNamesAsync(CancellationToken cancellationToken = default)
    {
        Check(cancellationToken);
        FakeTurn.Advance();
        return Task.FromResult<IReadOnlyList<string>>(databases.Keys.OrderBy(n => n, StringComparer.Ordinal).ToList());
    }

    private static async Task UpgradeAsync(FakeDatabase database, int version, Func<IIndexedDbUpgrade, Task>? upgrade)
    {
        var before = database.Snapshot();
        var oldVersion = database.Version;
        database.Version = version;
        var transaction = new FakeTransaction(database, null, IndexedDbMode.ReadWrite, default);
        try
        {
            if (upgrade is not null)
            {
                await upgrade(new FakeUpgrade(transaction, oldVersion, version)).ConfigureAwait(false);
            }
        }
        catch (Exception) when (!transaction.EndedByTurn())
        {
            database.Restore(before, oldVersion);
            throw;
        }
        catch (Exception)
        {
            throw FakeTransaction.EarlyUpgrade();
        }

        if (transaction.EndedByTurn())
        {
            throw FakeTransaction.EarlyUpgrade();
        }

        transaction.Complete();
    }

    private void Check(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsSupported)
        {
            throw new PlatformNotSupportedException("The fake IndexedDB is set as unsupported.");
        }
    }
}

internal sealed class FakeDatabase(string name)
{
    private TaskCompletionSource<bool>? closed;

    public string Name => name;

    public int Version { get; set; }

    public SortedDictionary<string, FakeStoreData> Stores { get; private set; } = new(StringComparer.Ordinal);

    public List<FakeConnection> Connections { get; } = new();

    public SortedDictionary<string, FakeStoreData> Snapshot()
    {
        var copy = new SortedDictionary<string, FakeStoreData>(StringComparer.Ordinal);
        foreach (var pair in Stores) copy[pair.Key] = pair.Value.Clone();
        return copy;
    }

    public void Restore(SortedDictionary<string, FakeStoreData> stores, int version)
    {
        Stores = stores;
        Version = version;
    }

    // Other connections get a version change (closing unless they handle it); while any stays open, the open is
    // blocked until it closes.
    public async Task GiveWayAsync(Action? onBlocked, CancellationToken cancellationToken)
    {
        foreach (var connection in Connections.ToArray()) connection.VersionChange();
        if (Connections.Count == 0) return;
        onBlocked?.Invoke();
        while (Connections.Count != 0)
        {
            closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (cancellationToken.Register(() => closed.TrySetCanceled(cancellationToken)))
            {
                await closed.Task.ConfigureAwait(false);
            }
        }
    }

    public void Closed(FakeConnection connection)
    {
        Connections.Remove(connection);
        if (Connections.Count == 0) closed?.TrySetResult(true);
    }
}

internal enum FakeValueKind
{
    Text,
    Bytes,
    Json,
}

internal sealed class FakeRecord(FakeValueKind kind, string? text, byte[]? bytes)
{
    public FakeValueKind Kind => kind;

    public string? Text => text;

    public byte[]? Bytes => bytes;

    public static FakeRecord OfText(string value) => new(FakeValueKind.Text, value, null);

    public static FakeRecord OfBytes(ReadOnlyMemory<byte> value) => new(FakeValueKind.Bytes, null, value.ToArray());

    public static FakeRecord OfJson(string json) => new(FakeValueKind.Json, json, null);
}

internal sealed class FakeIndexData(string name, string keyPath, bool unique, bool multiEntry)
{
    public string Name => name;

    public string KeyPath => keyPath;

    public bool Unique => unique;

    public bool MultiEntry => multiEntry;
}

internal sealed class FakeStoreData(string name, string? keyPath, bool autoIncrement)
{
    public string Name => name;

    public string? KeyPath => keyPath;

    public bool AutoIncrement => autoIncrement;

    public double NextKey { get; set; } = 1;

    public int Changes { get; private set; }

    public SortedDictionary<IndexedDbKey, FakeRecord> Records { get; private set; } = new();

    public SortedDictionary<string, FakeIndexData> Indexes { get; private set; } = new(StringComparer.Ordinal);

    public FakeStoreData Clone() => new(name, keyPath, autoIncrement)
    {
        NextKey = NextKey,
        Records = new SortedDictionary<IndexedDbKey, FakeRecord>(Records),
        Indexes = new SortedDictionary<string, FakeIndexData>(Indexes, StringComparer.Ordinal),
    };

    public void Set(IndexedDbKey key, FakeRecord? record)
    {
        if (record is null) Records.Remove(key);
        else Records[key] = record;
        Changes++;
    }

    // Writes a record and returns its key, enforcing key paths, key generators, Add's uniqueness and unique indexes.
    public IndexedDbKey Write(IndexedDbKey? key, FakeRecord record, bool add, Action<Action> undo)
    {
        IndexedDbKey resolved;
        var nextKey = NextKey;
        if (keyPath is not null)
        {
            if (key is not null) throw new BrowserException(BrowserError.Data, "The store '" + name + "' takes keys from its key path '" + keyPath + "'; don't pass a key.");
            if (record.Kind != FakeValueKind.Json) throw new BrowserException(BrowserError.Data, "The store '" + name + "' has a key path, so its values are objects (a typed store).");
            var node = JsonNode.Parse(record.Text!);
            if (FakeKeys.FromPath(node, keyPath) is IndexedDbKey found)
            {
                resolved = found;
                Bump(found);
            }
            else if (autoIncrement && node is JsonObject)
            {
                resolved = NextKey;
                NextKey++;
                FakeKeys.SetPath(node, keyPath, resolved.AsNumber());
                record = FakeRecord.OfJson(node.ToJsonString());
            }
            else
            {
                throw new BrowserException(BrowserError.Data, "The value has no valid key at the key path '" + keyPath + "'.");
            }
        }
        else if (key is IndexedDbKey given)
        {
            resolved = given;
            Bump(given);
        }
        else if (autoIncrement)
        {
            resolved = NextKey;
            NextKey++;
        }
        else
        {
            throw new BrowserException(BrowserError.Data, "The store '" + name + "' has no key path and no key generator, so a write needs a key.");
        }

        if (add && Records.ContainsKey(resolved))
        {
            NextKey = nextKey;
            throw new BrowserException(BrowserError.Constraint, "The store '" + name + "' already has a record with key " + resolved + ".");
        }

        foreach (var index in Indexes.Values.Where(i => i.Unique))
        {
            foreach (var indexKey in IndexKeys(index, record))
            {
                if (Records.Any(r => r.Key != resolved && IndexKeys(index, r.Value).Contains(indexKey)))
                {
                    NextKey = nextKey;
                    throw new BrowserException(BrowserError.Constraint, "The unique index '" + index.Name + "' already has the key " + indexKey + ".");
                }
            }
        }

        Records.TryGetValue(resolved, out var previous);
        undo(() =>
        {
            Set(resolved, previous);
            NextKey = nextKey;
        });
        Set(resolved, record);
        return resolved;
    }

    public void Bump(IndexedDbKey key)
    {
        if (autoIncrement && key.Kind == IndexedDbKeyKind.Number && key.AsNumber() >= NextKey)
        {
            NextKey = Math.Floor(key.AsNumber()) + 1;
        }
    }

    public static IEnumerable<IndexedDbKey> IndexKeys(FakeIndexData index, FakeRecord record)
    {
        if (record.Kind != FakeValueKind.Json) return Array.Empty<IndexedDbKey>();
        var node = FakeKeys.Navigate(JsonNode.Parse(record.Text!), index.KeyPath);
        if (index.MultiEntry && node is JsonArray array)
        {
            return array.Select(FakeKeys.FromNode).Where(k => k is not null).Select(k => k!.Value).Distinct().ToList();
        }

        return FakeKeys.FromNode(node) is IndexedDbKey key ? new[] { key } : Array.Empty<IndexedDbKey>();
    }

    // The records a store or index read sees, in its order: (key, primary key, record).
    public List<(IndexedDbKey Key, IndexedDbKey PrimaryKey, FakeRecord Record)> Ordered(string? index, IndexedDbKeyRange? range,
        IndexedDbOrder order)
    {
        List<(IndexedDbKey Key, IndexedDbKey PrimaryKey, FakeRecord Record)> list;
        if (index is null)
        {
            list = Records.Select(r => (r.Key, r.Key, r.Value)).ToList();
        }
        else
        {
            var definition = Index(index);
            list = new List<(IndexedDbKey, IndexedDbKey, FakeRecord)>();
            foreach (var record in Records)
            {
                foreach (var key in IndexKeys(definition, record.Value)) list.Add((key, record.Key, record.Value));
            }

            list.Sort((a, b) => a.Item1.CompareTo(b.Item1) is var c && c != 0 ? c : a.Item2.CompareTo(b.Item2));
        }

        if (range is not null) list = list.Where(e => range.Includes(e.Key)).ToList();
        switch (order)
        {
            case IndexedDbOrder.Descending:
                list.Reverse();
                break;
            case IndexedDbOrder.AscendingDistinct:
                list = list.Where((e, i) => i == 0 || list[i - 1].Key != e.Key).ToList();
                break;
            case IndexedDbOrder.DescendingDistinct:
                list = list.Where((e, i) => i == 0 || list[i - 1].Key != e.Key).Reverse().ToList();
                break;
        }

        return list;
    }

    public FakeIndexData Index(string index) =>
        Indexes.TryGetValue(index, out var definition)
            ? definition
            : throw new BrowserException(BrowserError.NotFound, "The store '" + name + "' has no index named '" + index + "'.");
}

internal static class FakeKeys
{
    public static JsonNode? Navigate(JsonNode? node, string path)
    {
        foreach (var part in path.Split('.'))
        {
            if (node is not JsonObject obj || !obj.TryGetPropertyValue(part, out node)) return null;
        }

        return node;
    }

    public static IndexedDbKey? FromPath(JsonNode? node, string path) => FromNode(Navigate(node, path));

    // A JSON value as a key: numbers and strings (dates are strings in typed values), and arrays of keys.
    public static IndexedDbKey? FromNode(JsonNode? node)
    {
        switch (node)
        {
            case JsonArray array:
                var items = new List<IndexedDbKey>();
                foreach (var item in array)
                {
                    if (FromNode(item) is not IndexedDbKey key) return null;
                    items.Add(key);
                }

                return IndexedDbKey.Array(items.ToArray());
            case JsonValue value when value.GetValueKind() == JsonValueKind.Number:
                return value.GetValue<double>();
            case JsonValue value when value.GetValueKind() == JsonValueKind.String:
                return value.GetValue<string>();
            default:
                return null;
        }
    }

    public static void SetPath(JsonNode? node, string path, double key)
    {
        var parts = path.Split('.');
        for (var i = 0; i < parts.Length - 1; i++)
        {
            var obj = (JsonObject)node!;
            if (obj[parts[i]] is not JsonObject next)
            {
                next = new JsonObject();
                obj[parts[i]] = next;
            }

            node = next;
        }

        ((JsonObject)node!)[parts[parts.Length - 1]] = key;
    }
}

internal sealed class FakeConnection(FakeDatabase database, IndexedDbOpenOptions? options) : IIndexedDbDatabase
{
    public string Name => database.Name;

    public int Version { get; } = database.Version;

    public IReadOnlyList<string> StoreNames => database.Stores.Keys.ToList();

    public bool IsClosed { get; private set; }

    public IIndexedDbTransaction BeginTransaction(IEnumerable<string> stores, IndexedDbMode mode = IndexedDbMode.ReadOnly,
        CancellationToken cancellationToken = default)
    {
        if (stores is null) throw new ArgumentNullException(nameof(stores));
        cancellationToken.ThrowIfCancellationRequested();
        if (IsClosed) throw new BrowserException(BrowserError.InvalidState, "The connection is closed.");
        var names = stores.ToList();
        if (names.Count == 0) throw new ArgumentException("A transaction uses at least one store.", nameof(stores));
        foreach (var store in names)
        {
            if (!database.Stores.ContainsKey(store)) throw new BrowserException(BrowserError.NotFound, "The database has no store named '" + store + "'.");
        }

        return new FakeTransaction(database, new HashSet<string>(names, StringComparer.Ordinal), mode, cancellationToken);
    }

    public IIndexedDbTransaction BeginTransaction(string store, IndexedDbMode mode = IndexedDbMode.ReadOnly,
        CancellationToken cancellationToken = default) =>
        BeginTransaction(new[] { store ?? throw new ArgumentNullException(nameof(store)) }, mode, cancellationToken);

    public void VersionChange()
    {
        if (options?.OnVersionChange is { } handler) handler(this);
        else Dispose();
    }

    public void Dispose()
    {
        if (IsClosed) return;
        IsClosed = true;
        database.Closed(this);
    }
}

internal sealed class FakeTransaction : IIndexedDbTransaction
{
    private const string FinishedMessage =
        "The transaction has already finished. IndexedDB commits a transaction once its code awaits something other than " +
        "the transaction's own requests (a timer, a fetch, Task.Yield); await only its requests until it is done.";

    private readonly FakeDatabase database;
    private readonly HashSet<string>? scope;
    private readonly FakeTurn.Counter turns;
    private readonly long turn;
    private readonly List<Action> undo = new();
    private readonly CancellationTokenRegistration cancellation;
    private readonly CancellationToken cancellationToken;
    private bool finished;
    private bool endedEarly;
    private bool aborted;
    private bool disposed;

    // A null scope is an upgrade's transaction, over every store.
    public FakeTransaction(FakeDatabase database, HashSet<string>? scope, IndexedDbMode mode, CancellationToken cancellationToken)
    {
        this.database = database;
        this.scope = scope;
        Mode = mode;
        turns = FakeTurn.Enter();
        turn = turns.Value;
        this.cancellationToken = cancellationToken;
        if (cancellationToken.CanBeCanceled) cancellation = cancellationToken.Register(Abort);
    }

    public IndexedDbMode Mode { get; }

    public FakeDatabase Database => database;

    public static BrowserException EarlyUpgrade() => new(BrowserError.TransactionInactive,
        "The upgrade's transaction finished before the upgrade callback did: the callback awaited something other than " +
        "the upgrade's own requests, so the upgrade committed part done. The connection was closed.");

    public bool EndedByTurn()
    {
        if (!finished && turns.Value != turn)
        {
            finished = true;
            endedEarly = true;
            undo.Clear();
            return true;
        }

        return finished && !aborted;
    }

    public void Complete()
    {
        finished = true;
        undo.Clear();
    }

    /// <summary>The store a request uses, after the transaction's checks.</summary>
    public FakeStoreData Use(string store, bool write)
    {
        if (disposed) throw new ObjectDisposedException(nameof(IIndexedDbTransaction));
        EndedByTurn();
        if (finished) throw new BrowserException(BrowserError.TransactionInactive, FinishedMessage);
        if (scope is not null && !scope.Contains(store)) throw new BrowserException(BrowserError.NotFound, "The transaction does not use the store '" + store + "'.");
        if (write && Mode == IndexedDbMode.ReadOnly) throw new BrowserException(BrowserError.ReadOnly, "The transaction is read-only.");
        return database.Stores.TryGetValue(store, out var data)
            ? data
            : throw new BrowserException(BrowserError.NotFound, "The database has no store named '" + store + "'.");
    }

    /// <summary>Checks that the upgrade's transaction is still active, for a schema change.</summary>
    public void UseSchema()
    {
        EndedByTurn();
        if (finished) throw new BrowserException(BrowserError.TransactionInactive, FinishedMessage);
    }

    public void Undo(Action action) => undo.Add(action);

    public IIndexedDbStore Store(string name) => new FakeRawStore(this, name ?? throw new ArgumentNullException(nameof(name)));

    public IIndexedDbStore<T> Store<T>(string name, BrowserJsonTypeInfo<T> typeInfo)
    {
        if (typeInfo is null) throw new ArgumentNullException(nameof(typeInfo));
        return new FakeStore<T>(this, name ?? throw new ArgumentNullException(nameof(name)), null,
            value => BrowserJson.Stringify(value, typeInfo), json => BrowserJson.Parse(json, typeInfo));
    }

    public IIndexedDbStore<T> Store<T>(string name, JsonTypeInfo<T> typeInfo)
    {
        if (typeInfo is null) throw new ArgumentNullException(nameof(typeInfo));
        return new FakeStore<T>(this, name ?? throw new ArgumentNullException(nameof(name)), null,
            value => JsonSerializer.Serialize(value, typeInfo), json => JsonSerializer.Deserialize(json, typeInfo)!);
    }

    public Task CommitAsync()
    {
        if (disposed) throw new ObjectDisposedException(nameof(IIndexedDbTransaction));
        EndedByTurn();
        if (aborted) return Task.FromException(new OperationCanceledException("The transaction was aborted.", cancellationToken));
        if (endedEarly) return Task.FromException(new BrowserException(BrowserError.TransactionInactive, FinishedMessage));
        Complete();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        cancellation.Dispose();
        EndedByTurn();
        if (!finished) Abort();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return default;
    }

    private void Abort()
    {
        if (finished) return;
        for (var i = undo.Count - 1; i >= 0; i--) undo[i]();
        undo.Clear();
        finished = true;
        aborted = true;
    }
}

internal static class FakeRequest
{
    public static Task Run(Action action)
    {
        try
        {
            action();
            return Task.CompletedTask;
        }
        catch (Exception e)
        {
            return Task.FromException(e);
        }
    }

    public static Task<T> Run<T>(Func<T> function)
    {
        try
        {
            return Task.FromResult(function());
        }
        catch (Exception e)
        {
            return Task.FromException<T>(e);
        }
    }

    public static void Delete(FakeTransaction transaction, FakeStoreData data, Func<IndexedDbKey, bool> match)
    {
        foreach (var key in data.Records.Keys.Where(match).ToList())
        {
            var previous = data.Records[key];
            transaction.Undo(() => data.Set(key, previous));
            data.Set(key, null);
        }
    }

    public static IReadOnlyList<T> Take<T>(IEnumerable<T> items, int? limit)
    {
        if (limit is int value && value <= 0) throw new ArgumentOutOfRangeException(nameof(limit), "A limit is positive; pass null for none.");
        return (limit is int max ? items.Take(max) : items).ToList();
    }
}

internal sealed class FakeStore<T>(FakeTransaction transaction, string store, string? index, Func<T, string> toJson, Func<string, T> fromJson)
    : IIndexedDbStore<T>
{
    public string Name => index ?? store;

    public Task<T?> GetAsync(IndexedDbKey key) => FakeRequest.Run(() =>
    {
        var data = transaction.Use(store, false);
        var match = data.Ordered(index, IndexedDbKeyRange.Exactly(key), IndexedDbOrder.Ascending);
        return match.Count == 0 ? default : Read(match[0].Record);
    });

    public Task<IReadOnlyList<T>> GetAllAsync(IndexedDbKeyRange? range = null, int? limit = null) => FakeRequest.Run(() =>
        FakeRequest.Take(transaction.Use(store, false).Ordered(index, range, IndexedDbOrder.Ascending).Select(e => Read(e.Record)), limit));

    public Task<IReadOnlyList<IndexedDbKey>> GetAllKeysAsync(IndexedDbKeyRange? range = null, int? limit = null) => FakeRequest.Run(() =>
        FakeRequest.Take(transaction.Use(store, false).Ordered(index, range, IndexedDbOrder.Ascending).Select(e => e.PrimaryKey), limit));

    public Task<int> CountAsync(IndexedDbKeyRange? range = null) => FakeRequest.Run(() =>
        transaction.Use(store, false).Ordered(index, range, IndexedDbOrder.Ascending).Count);

    public async IAsyncEnumerable<IndexedDbEntry<T>> ReadAsync(IndexedDbKeyRange? range = null,
        IndexedDbOrder order = IndexedDbOrder.Ascending, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        var data = transaction.Use(store, false);
        var list = data.Ordered(index, range, order);
        var changes = data.Changes;
        var position = 0;
        (IndexedDbKey Key, IndexedDbKey PrimaryKey)? last = null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            data = transaction.Use(store, false);
            if (data.Changes != changes && last is { } at)
            {
                // The records changed under the cursor: continue after the last record read, as a cursor does.
                list = data.Ordered(index, range, order);
                changes = data.Changes;
                position = list.FindIndex(e => After(e.Key, e.PrimaryKey, at.Key, at.PrimaryKey, order));
                if (position < 0) position = list.Count;
            }

            if (position >= list.Count) yield break;
            var entry = list[position++];
            last = (entry.Key, entry.PrimaryKey);
            yield return new IndexedDbEntry<T>(entry.Key, entry.PrimaryKey, Read(entry.Record));
        }
    }

    public Task PutAsync(T value) => FakeRequest.Run(() => Write(null, value, false));

    public Task PutAsync(IndexedDbKey key, T value) => FakeRequest.Run(() => Write(key, value, false));

    public Task<IndexedDbKey> AddAsync(T value) => FakeRequest.Run(() => Write(null, value, true));

    public Task<IndexedDbKey> AddAsync(IndexedDbKey key, T value) => FakeRequest.Run(() => Write(key, value, true));

    public Task DeleteAsync(IndexedDbKey key) => FakeRequest.Run(() =>
        FakeRequest.Delete(transaction, transaction.Use(store, true), k => k == key));

    public Task DeleteAsync(IndexedDbKeyRange range)
    {
        if (range is null) throw new ArgumentNullException(nameof(range));
        return FakeRequest.Run(() => FakeRequest.Delete(transaction, transaction.Use(store, true), range.Includes));
    }

    public Task ClearAsync() => FakeRequest.Run(() => FakeRequest.Delete(transaction, transaction.Use(store, true), _ => true));

    public IIndexedDbReader<T> Index(string name) =>
        new FakeStore<T>(transaction, store, name ?? throw new ArgumentNullException(nameof(name)), toJson, fromJson);

    private IndexedDbKey Write(IndexedDbKey? key, T value, bool add) =>
        transaction.Use(store, true).Write(key, FakeRecord.OfJson(toJson(value)), add, transaction.Undo);

    private T Read(FakeRecord record) =>
        record.Kind == FakeValueKind.Json
            ? fromJson(record.Text!)
            : throw new BrowserException(BrowserError.Data, "The value is " + (record.Kind == FakeValueKind.Text ? "text" : "bytes") + ", not an object.");

    private static bool After(IndexedDbKey key, IndexedDbKey primary, IndexedDbKey lastKey, IndexedDbKey lastPrimary, IndexedDbOrder order)
    {
        var c = key.CompareTo(lastKey);
        if (c == 0) c = order is IndexedDbOrder.AscendingDistinct or IndexedDbOrder.DescendingDistinct ? 0 : primary.CompareTo(lastPrimary);
        return order is IndexedDbOrder.Descending or IndexedDbOrder.DescendingDistinct ? c < 0 : c > 0;
    }
}

internal sealed class FakeRawStore(FakeTransaction transaction, string store) : IIndexedDbStore
{
    public string Name => store;

    public Task PutAsync(IndexedDbKey key, string value)
    {
        if (value is null) throw new ArgumentNullException(nameof(value));
        return FakeRequest.Run(() => transaction.Use(store, true).Write(key, FakeRecord.OfText(value), false, transaction.Undo));
    }

    public Task PutAsync(IndexedDbKey key, ReadOnlyMemory<byte> value) =>
        FakeRequest.Run(() => transaction.Use(store, true).Write(key, FakeRecord.OfBytes(value), false, transaction.Undo));

    public Task<IndexedDbKey> AddAsync(string value)
    {
        if (value is null) throw new ArgumentNullException(nameof(value));
        return FakeRequest.Run(() => transaction.Use(store, true).Write(null, FakeRecord.OfText(value), true, transaction.Undo));
    }

    public Task<IndexedDbKey> AddAsync(ReadOnlyMemory<byte> value) =>
        FakeRequest.Run(() => transaction.Use(store, true).Write(null, FakeRecord.OfBytes(value), true, transaction.Undo));

    public Task<string?> GetStringAsync(IndexedDbKey key) => FakeRequest.Run(() =>
    {
        if (!transaction.Use(store, false).Records.TryGetValue(key, out var record)) return null;
        return record.Kind == FakeValueKind.Text ? record.Text : throw new BrowserException(BrowserError.Data, "The value is not text.");
    });

    public Task<byte[]?> GetBytesAsync(IndexedDbKey key) => FakeRequest.Run(() =>
    {
        if (!transaction.Use(store, false).Records.TryGetValue(key, out var record)) return null;
        return record.Kind == FakeValueKind.Bytes ? (byte[])record.Bytes!.Clone() : throw new BrowserException(BrowserError.Data, "The value is not bytes.");
    });

    public Task<IReadOnlyList<IndexedDbKey>> GetAllKeysAsync(IndexedDbKeyRange? range = null, int? limit = null) => FakeRequest.Run(() =>
        FakeRequest.Take(transaction.Use(store, false).Records.Keys.Where(k => range is null || range.Includes(k)), limit));

    public Task<int> CountAsync(IndexedDbKeyRange? range = null) => FakeRequest.Run(() =>
        transaction.Use(store, false).Records.Keys.Count(k => range is null || range.Includes(k)));

    public Task DeleteAsync(IndexedDbKey key) => FakeRequest.Run(() =>
        FakeRequest.Delete(transaction, transaction.Use(store, true), k => k == key));

    public Task DeleteAsync(IndexedDbKeyRange range)
    {
        if (range is null) throw new ArgumentNullException(nameof(range));
        return FakeRequest.Run(() => FakeRequest.Delete(transaction, transaction.Use(store, true), range.Includes));
    }

    public Task ClearAsync() => FakeRequest.Run(() => FakeRequest.Delete(transaction, transaction.Use(store, true), _ => true));
}

internal sealed class FakeUpgrade(FakeTransaction transaction, int oldVersion, int newVersion) : IIndexedDbUpgrade
{
    public int OldVersion => oldVersion;

    public int NewVersion => newVersion;

    public IReadOnlyList<string> StoreNames => transaction.Database.Stores.Keys.ToList();

    public IIndexedDbStoreSchema CreateStore(string name, string? keyPath = null, bool autoIncrement = false)
    {
        if (name is null) throw new ArgumentNullException(nameof(name));
        transaction.UseSchema();
        if (transaction.Database.Stores.ContainsKey(name)) throw new BrowserException(BrowserError.Constraint, "The database already has a store named '" + name + "'.");
        var data = new FakeStoreData(name, string.IsNullOrEmpty(keyPath) ? null : keyPath, autoIncrement);
        transaction.Database.Stores[name] = data;
        return new FakeSchema(transaction, data);
    }

    public IIndexedDbStoreSchema Schema(string name)
    {
        if (name is null) throw new ArgumentNullException(nameof(name));
        return transaction.Database.Stores.TryGetValue(name, out var data)
            ? new FakeSchema(transaction, data)
            : throw new BrowserException(BrowserError.NotFound, "The database has no store named '" + name + "'.");
    }

    public void DeleteStore(string name)
    {
        if (name is null) throw new ArgumentNullException(nameof(name));
        transaction.UseSchema();
        if (!transaction.Database.Stores.Remove(name)) throw new BrowserException(BrowserError.NotFound, "The database has no store named '" + name + "'.");
    }

    public IIndexedDbStore Store(string name) => transaction.Store(name);

    public IIndexedDbStore<T> Store<T>(string name, BrowserJsonTypeInfo<T> typeInfo) => transaction.Store(name, typeInfo);

    public IIndexedDbStore<T> Store<T>(string name, JsonTypeInfo<T> typeInfo) => transaction.Store(name, typeInfo);
}

internal sealed class FakeSchema(FakeTransaction transaction, FakeStoreData data) : IIndexedDbStoreSchema
{
    public string Name => data.Name;

    public string? KeyPath => data.KeyPath;

    public bool AutoIncrement => data.AutoIncrement;

    public IReadOnlyList<string> IndexNames => data.Indexes.Keys.ToList();

    public void CreateIndex(string name, string keyPath, bool unique = false, bool multiEntry = false)
    {
        if (name is null) throw new ArgumentNullException(nameof(name));
        if (keyPath is null) throw new ArgumentNullException(nameof(keyPath));
        transaction.UseSchema();
        if (data.Indexes.ContainsKey(name)) throw new BrowserException(BrowserError.Constraint, "The store '" + data.Name + "' already has an index named '" + name + "'.");
        var index = new FakeIndexData(name, keyPath, unique, multiEntry);
        if (unique)
        {
            var keys = data.Records.Values.SelectMany(r => FakeStoreData.IndexKeys(index, r)).ToList();
            if (keys.Count != keys.Distinct().Count()) throw new BrowserException(BrowserError.Constraint, "The existing records break the unique index '" + name + "'.");
        }

        data.Indexes[name] = index;
    }

    public void DeleteIndex(string name)
    {
        if (name is null) throw new ArgumentNullException(nameof(name));
        transaction.UseSchema();
        if (!data.Indexes.Remove(name)) throw new BrowserException(BrowserError.NotFound, "The store '" + data.Name + "' has no index named '" + name + "'.");
    }
}
