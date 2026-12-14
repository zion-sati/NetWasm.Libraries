// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace NetWasm.Browser;

/// <summary>IndexedDB: the origin's databases of object stores, in pages and workers.</summary>
/// <remarks>
/// A transaction stays open while its code awaits only the transaction's own requests. Awaiting anything else (a
/// timer, a fetch, <c>Task.Yield</c>) can let the browser commit it, and its next request or
/// <see cref="IIndexedDbTransaction.CommitAsync"/> then throws <see cref="BrowserException"/> with
/// <see cref="BrowserError.TransactionInactive"/>.
/// </remarks>
public interface IIndexedDb
{
    /// <summary>Whether IndexedDB is available here: in pages and workers, not in Node.js.</summary>
    bool IsSupported { get; }

    /// <summary>Opens database <paramref name="name"/> at <paramref name="version"/> (1 or more), creating it if it
    /// does not exist.</summary>
    /// <param name="name">The database name.</param>
    /// <param name="version">The schema version. A higher version than the database's runs
    /// <paramref name="upgrade"/>; a lower one throws <see cref="BrowserException"/> with
    /// <see cref="BrowserError.Version"/>.</param>
    /// <param name="upgrade">Changes the schema from <see cref="IIndexedDbUpgrade.OldVersion"/> to
    /// <see cref="IIndexedDbUpgrade.NewVersion"/>, inside the upgrade's transaction. It may await the upgrade's
    /// requests (to move rows, for example), but nothing else: if the transaction finishes before the callback does,
    /// the connection is closed and this throws <see cref="BrowserException"/> with
    /// <see cref="BrowserError.TransactionInactive"/>. A throw aborts the upgrade and is rethrown.</param>
    /// <param name="options">How the connection gives way to other connections.</param>
    /// <param name="cancellationToken">Cancels the open.</param>
    Task<IIndexedDbDatabase> OpenAsync(string name, int version, Func<IIndexedDbUpgrade, Task>? upgrade = null,
        IndexedDbOpenOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Deletes database <paramref name="name"/>; does nothing if it does not exist. Waits while open
    /// connections hold it.</summary>
    Task DeleteDatabaseAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>The names of the origin's databases.</summary>
    Task<IReadOnlyList<string>> GetDatabaseNamesAsync(CancellationToken cancellationToken = default);
}

/// <summary>An open connection to a database. Dispose it to close the connection.</summary>
public interface IIndexedDbDatabase : IDisposable
{
    /// <summary>The database name.</summary>
    string Name { get; }

    /// <summary>The schema version.</summary>
    int Version { get; }

    /// <summary>The object store names, in order.</summary>
    IReadOnlyList<string> StoreNames { get; }

    /// <summary>Whether the connection is closed: disposed, or closed to let another connection upgrade or delete
    /// the database.</summary>
    bool IsClosed { get; }

    /// <summary>Starts a transaction over <paramref name="stores"/>.</summary>
    /// <param name="stores">The stores the transaction uses.</param>
    /// <param name="mode">Whether it writes.</param>
    /// <param name="cancellationToken">Aborts the transaction when cancelled.</param>
    IIndexedDbTransaction BeginTransaction(IEnumerable<string> stores, IndexedDbMode mode = IndexedDbMode.ReadOnly,
        CancellationToken cancellationToken = default);

    /// <summary>Starts a transaction over one store.</summary>
    IIndexedDbTransaction BeginTransaction(string store, IndexedDbMode mode = IndexedDbMode.ReadOnly,
        CancellationToken cancellationToken = default);
}

/// <summary>A transaction. Call <see cref="CommitAsync"/> to commit; disposing it without committing rolls it back,
/// as in .NET data access.</summary>
/// <remarks>The browser also commits a transaction on its own once its code awaits something other than the
/// transaction's requests; after that, disposing it cannot roll it back.</remarks>
public interface IIndexedDbTransaction : IAsyncDisposable, IDisposable
{
    /// <summary>Whether the transaction writes.</summary>
    IndexedDbMode Mode { get; }

    /// <summary>A store whose values are text or bytes, with keys given apart from the values.</summary>
    IIndexedDbStore Store(string name);

    /// <summary>A store whose values are <typeparamref name="T"/>, kept as objects (their JSON), so key paths and
    /// indexes can read their properties.</summary>
    IIndexedDbStore<T> Store<T>(string name, BrowserJsonTypeInfo<T> typeInfo);

    /// <summary>A store whose values are <typeparamref name="T"/>, written and read with System.Text.Json and kept as
    /// objects, so key paths and indexes can read their properties.</summary>
    IIndexedDbStore<T> Store<T>(string name, JsonTypeInfo<T> typeInfo);

    /// <summary>Commits the transaction and waits until it is durable. A failure (a constraint, a full disk) throws
    /// <see cref="BrowserException"/>. If the browser already committed the transaction because its code awaited
    /// something other than its requests, this throws <see cref="BrowserException"/> with
    /// <see cref="BrowserError.TransactionInactive"/>, although the data is written, so that await gets found.</summary>
    Task CommitAsync();
}

/// <summary>The schema change that <see cref="IIndexedDb.OpenAsync"/> runs when the version rises. Its stores read
/// and write inside the upgrade's transaction.</summary>
public interface IIndexedDbUpgrade
{
    /// <summary>The database's version before the upgrade; 0 for a new database.</summary>
    int OldVersion { get; }

    /// <summary>The version being opened.</summary>
    int NewVersion { get; }

    /// <summary>The object store names, as they stand.</summary>
    IReadOnlyList<string> StoreNames { get; }

    /// <summary>Creates a store.</summary>
    /// <param name="name">The store name.</param>
    /// <param name="keyPath">The property (a JSON name, dotted for nested properties) holding each value's key, for
    /// typed stores; <see langword="null"/> to give keys apart from values.</param>
    /// <param name="autoIncrement">Whether the store generates keys.</param>
    IIndexedDbStoreSchema CreateStore(string name, string? keyPath = null, bool autoIncrement = false);

    /// <summary>The schema of an existing store, to add or remove indexes.</summary>
    IIndexedDbStoreSchema Schema(string name);

    /// <summary>Deletes a store and its data.</summary>
    void DeleteStore(string name);

    /// <summary>A text or bytes store, read and written inside the upgrade.</summary>
    IIndexedDbStore Store(string name);

    /// <summary>A typed store, read and written inside the upgrade.</summary>
    IIndexedDbStore<T> Store<T>(string name, BrowserJsonTypeInfo<T> typeInfo);

    /// <summary>A typed store over System.Text.Json, read and written inside the upgrade.</summary>
    IIndexedDbStore<T> Store<T>(string name, JsonTypeInfo<T> typeInfo);
}

/// <summary>A store's schema, changed during an upgrade.</summary>
public interface IIndexedDbStoreSchema
{
    /// <summary>The store name.</summary>
    string Name { get; }

    /// <summary>The key path; <see langword="null"/> when keys are given apart from values.</summary>
    string? KeyPath { get; }

    /// <summary>Whether the store generates keys.</summary>
    bool AutoIncrement { get; }

    /// <summary>The index names, in order.</summary>
    IReadOnlyList<string> IndexNames { get; }

    /// <summary>Creates an index over the property at <paramref name="keyPath"/> (a JSON name, dotted for nested
    /// properties).</summary>
    /// <param name="name">The index name.</param>
    /// <param name="keyPath">The indexed property.</param>
    /// <param name="unique">Whether two records may not share an index key.</param>
    /// <param name="multiEntry">Whether an array property indexes each element.</param>
    void CreateIndex(string name, string keyPath, bool unique = false, bool multiEntry = false);

    /// <summary>Deletes an index.</summary>
    void DeleteIndex(string name);
}

/// <summary>A store whose values are text or bytes, keyed apart from the values.</summary>
public interface IIndexedDbStore
{
    /// <summary>The store name.</summary>
    string Name { get; }

    /// <summary>Writes <paramref name="value"/> at <paramref name="key"/>, replacing any value there.</summary>
    Task PutAsync(IndexedDbKey key, string value);

    /// <summary>Writes <paramref name="value"/> at <paramref name="key"/>, replacing any value there.</summary>
    Task PutAsync(IndexedDbKey key, ReadOnlyMemory<byte> value);

    /// <summary>Adds <paramref name="value"/> under a generated key (an auto-increment store) and returns the
    /// key.</summary>
    Task<IndexedDbKey> AddAsync(string value);

    /// <summary>Adds <paramref name="value"/> under a generated key (an auto-increment store) and returns the
    /// key.</summary>
    Task<IndexedDbKey> AddAsync(ReadOnlyMemory<byte> value);

    /// <summary>The text at <paramref name="key"/>; <see langword="null"/> when absent. A value that is not text
    /// throws <see cref="BrowserException"/> with <see cref="BrowserError.Data"/>.</summary>
    Task<string?> GetStringAsync(IndexedDbKey key);

    /// <summary>The bytes at <paramref name="key"/>; <see langword="null"/> when absent. A value that is not bytes
    /// throws <see cref="BrowserException"/> with <see cref="BrowserError.Data"/>.</summary>
    Task<byte[]?> GetBytesAsync(IndexedDbKey key);

    /// <summary>The keys in <paramref name="range"/> (all when <see langword="null"/>), in order, at most
    /// <paramref name="limit"/>.</summary>
    Task<IReadOnlyList<IndexedDbKey>> GetAllKeysAsync(IndexedDbKeyRange? range = null, int? limit = null);

    /// <summary>The number of records in <paramref name="range"/> (all when <see langword="null"/>).</summary>
    Task<int> CountAsync(IndexedDbKeyRange? range = null);

    /// <summary>Deletes the record at <paramref name="key"/>, if any.</summary>
    Task DeleteAsync(IndexedDbKey key);

    /// <summary>Deletes the records in <paramref name="range"/>.</summary>
    Task DeleteAsync(IndexedDbKeyRange range);

    /// <summary>Deletes every record.</summary>
    Task ClearAsync();
}

/// <summary>Reads typed records from a store or an index.</summary>
public interface IIndexedDbReader<T>
{
    /// <summary>The store or index name.</summary>
    string Name { get; }

    /// <summary>The value at <paramref name="key"/> (for an index, the first record with that index key);
    /// <see langword="default"/> when absent.</summary>
    Task<T?> GetAsync(IndexedDbKey key);

    /// <summary>The values in <paramref name="range"/> (all when <see langword="null"/>), in key order, at most
    /// <paramref name="limit"/>. Fetched in one request.</summary>
    Task<IReadOnlyList<T>> GetAllAsync(IndexedDbKeyRange? range = null, int? limit = null);

    /// <summary>The primary keys of the records in <paramref name="range"/>, in key order, at most
    /// <paramref name="limit"/>.</summary>
    Task<IReadOnlyList<IndexedDbKey>> GetAllKeysAsync(IndexedDbKeyRange? range = null, int? limit = null);

    /// <summary>The number of records in <paramref name="range"/> (all when <see langword="null"/>).</summary>
    Task<int> CountAsync(IndexedDbKeyRange? range = null);

    /// <summary>Reads the records in <paramref name="range"/> in <paramref name="order"/> with a cursor, fetching
    /// them in batches. Consume it inside the transaction, awaiting only the transaction's requests in the loop
    /// body.</summary>
    IAsyncEnumerable<IndexedDbEntry<T>> ReadAsync(IndexedDbKeyRange? range = null,
        IndexedDbOrder order = IndexedDbOrder.Ascending, CancellationToken cancellationToken = default);
}

/// <summary>A store whose values are <typeparamref name="T"/>.</summary>
public interface IIndexedDbStore<T> : IIndexedDbReader<T>
{
    /// <summary>Writes <paramref name="value"/>, keyed by its key path property (or a generated key), replacing any
    /// value there.</summary>
    Task PutAsync(T value);

    /// <summary>Writes <paramref name="value"/> at <paramref name="key"/> (a store without a key path), replacing
    /// any value there.</summary>
    Task PutAsync(IndexedDbKey key, T value);

    /// <summary>Adds <paramref name="value"/>, keyed by its key path property or a generated key, and returns the
    /// key. An existing key throws <see cref="BrowserException"/> with <see cref="BrowserError.Constraint"/>.</summary>
    Task<IndexedDbKey> AddAsync(T value);

    /// <summary>Adds <paramref name="value"/> at <paramref name="key"/> (a store without a key path). An existing key
    /// throws <see cref="BrowserException"/> with <see cref="BrowserError.Constraint"/>.</summary>
    Task<IndexedDbKey> AddAsync(IndexedDbKey key, T value);

    /// <summary>Deletes the record at <paramref name="key"/>, if any.</summary>
    Task DeleteAsync(IndexedDbKey key);

    /// <summary>Deletes the records in <paramref name="range"/>.</summary>
    Task DeleteAsync(IndexedDbKeyRange range);

    /// <summary>Deletes every record.</summary>
    Task ClearAsync();

    /// <summary>An index of the store.</summary>
    IIndexedDbReader<T> Index(string name);
}
