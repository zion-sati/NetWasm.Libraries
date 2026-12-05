// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices.JavaScript;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.Browser.Interop;

namespace NetWasm.Browser;

/// <summary>IndexedDB, in pages and workers. See <see cref="IIndexedDb"/>.</summary>
/// <remarks>Use <see cref="Default"/> where code should be testable (pass it as an <see cref="IIndexedDb"/>, and use
/// <c>FakeIndexedDb</c> from NetWasm.Browser.Testing in tests), and the static members where it need not be.</remarks>
public static class IndexedDb
{
    /// <summary>The origin's IndexedDB.</summary>
    public static IIndexedDb Default { get; } = new Current();

    /// <inheritdoc cref="IIndexedDb.IsSupported"/>
    public static bool IsSupported => Default.IsSupported;

    /// <inheritdoc cref="IIndexedDb.OpenAsync"/>
    public static Task<IIndexedDbDatabase> OpenAsync(string name, int version, Func<IIndexedDbUpgrade, Task>? upgrade = null,
        IndexedDbOpenOptions? options = null, CancellationToken cancellationToken = default) =>
        Default.OpenAsync(name, version, upgrade, options, cancellationToken);

    /// <inheritdoc cref="IIndexedDb.DeleteDatabaseAsync"/>
    public static Task DeleteDatabaseAsync(string name, CancellationToken cancellationToken = default) =>
        Default.DeleteDatabaseAsync(name, cancellationToken);

    /// <inheritdoc cref="IIndexedDb.GetDatabaseNamesAsync"/>
    public static Task<IReadOnlyList<string>> GetDatabaseNamesAsync(CancellationToken cancellationToken = default) =>
        Default.GetDatabaseNamesAsync(cancellationToken);

    private sealed class Current : IIndexedDb
    {
        public bool IsSupported => IndexedDbInterop.Supported() != 0;

        public async Task<IIndexedDbDatabase> OpenAsync(string name, int version, Func<IIndexedDbUpgrade, Task>? upgrade = null,
            IndexedDbOpenOptions? options = null, CancellationToken cancellationToken = default)
        {
            Guard.NotNull(name, nameof(name));
            if (version < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(version), "A database version is 1 or more.");
            }

            Require(cancellationToken);
            var openId = IndexedDbInterop.Open(name, version);
            BrowserResult.ThrowIfError(openId, cancellationToken);
            using var open = new BrowserHandle(openId);
            using var blocked = options?.OnBlocked is { } onBlocked ? IndexedDbInterop.WatchOpen(openId, _ => onBlocked()) : null;
            var step = BrowserResult.TakeDoubles(await IndexedDbInterop.OpenStep(openId).ConfigureAwait(false), cancellationToken);
            if (step[0] == 1)
            {
                step = await UpgradeAsync(openId, (int)step[1], (int)step[2], upgrade).ConfigureAwait(false);
            }

            var database = new BrowserIndexedDbDatabase(IndexedDbInterop.OpenDatabase(openId), name, (int)step[2], options);
            if (cancellationToken.IsCancellationRequested)
            {
                database.Dispose();
                cancellationToken.ThrowIfCancellationRequested();
            }

            return database;
        }

        // Runs the upgrade callback inside the version-change transaction, then waits for the open to end. The
        // JavaScript side fails the open if that transaction completed before the callback did.
        private static async Task<double[]> UpgradeAsync(int openId, int oldVersion, int newVersion, Func<IIndexedDbUpgrade, Task>? upgrade)
        {
            Exception? failure = null;
            using (var transaction = new BrowserHandle(IndexedDbInterop.UpgradeTransaction(openId)))
            {
                try
                {
                    if (upgrade is not null)
                    {
                        await upgrade(new BrowserIndexedDbUpgrade(transaction, oldVersion, newVersion)).ConfigureAwait(false);
                    }
                }
                catch (Exception e)
                {
                    failure = e;
                    IndexedDbInterop.AbortUpgrade(openId);
                }

                IndexedDbInterop.UpgradeFinished(openId);
            }

            var result = await IndexedDbInterop.OpenStep(openId).ConfigureAwait(false);
            if (failure is not null)
            {
                // An upgrade that finished early is the cause; the callback's own failure (its next request on the
                // finished transaction) only follows from it.
                if (result < 0 && BrowserResult.ToException(result) is BrowserException { Error: BrowserError.TransactionInactive } early)
                {
                    throw early;
                }

                if (result > 0)
                {
                    BrowserResult.Drop(result);
                }

                ExceptionDispatchInfo.Capture(failure).Throw();
            }

            return BrowserResult.TakeDoubles(result);
        }

        public async Task DeleteDatabaseAsync(string name, CancellationToken cancellationToken = default)
        {
            Guard.NotNull(name, nameof(name));
            Require(cancellationToken);
            BrowserResult.ThrowIfError(await IndexedDbInterop.DeleteDatabase(name).ConfigureAwait(false), cancellationToken);
        }

        public async Task<IReadOnlyList<string>> GetDatabaseNamesAsync(CancellationToken cancellationToken = default)
        {
            Require(cancellationToken);
            return BrowserResult.TakeStrings(await IndexedDbInterop.DatabaseNames().ConfigureAwait(false), cancellationToken);
        }

        private void Require(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsSupported)
            {
                throw new PlatformNotSupportedException("IndexedDB is not available here: it is in pages and workers, not in Node.js.");
            }
        }
    }
}

internal sealed class BrowserIndexedDbDatabase : IIndexedDbDatabase
{
    private readonly BrowserHandle handle;
    private readonly JSSubscription? watch;

    public BrowserIndexedDbDatabase(int id, string name, int version, IndexedDbOpenOptions? options)
    {
        handle = new BrowserHandle(id);
        Name = name;
        Version = version;
        if (options?.OnVersionChange is { } onVersionChange)
        {
            watch = IndexedDbInterop.WatchDatabase(id, _ => onVersionChange(this));
        }
    }

    public string Name { get; }

    public int Version { get; }

    public IReadOnlyList<string> StoreNames => IndexedDbInterop.StoreNames(Id);

    public bool IsClosed => handle.IsDisposed || IndexedDbInterop.IsClosed(handle.Id) != 0;

    private int Id
    {
        get
        {
            handle.ThrowIfDisposed();
            return handle.Id;
        }
    }

    public IIndexedDbTransaction BeginTransaction(IEnumerable<string> stores, IndexedDbMode mode = IndexedDbMode.ReadOnly,
        CancellationToken cancellationToken = default)
    {
        Guard.NotNull(stores, nameof(stores));
        cancellationToken.ThrowIfCancellationRequested();
        var names = new List<string>(stores).ToArray();
        if (names.Length == 0)
        {
            throw new ArgumentException("A transaction uses at least one store.", nameof(stores));
        }

        var id = IndexedDbInterop.Begin(Id, names, (int)mode);
        BrowserResult.ThrowIfError(id, cancellationToken);
        return new BrowserIndexedDbTransaction(id, mode, cancellationToken);
    }

    public IIndexedDbTransaction BeginTransaction(string store, IndexedDbMode mode = IndexedDbMode.ReadOnly,
        CancellationToken cancellationToken = default)
    {
        Guard.NotNull(store, nameof(store));
        return BeginTransaction(new[] { store }, mode, cancellationToken);
    }

    public void Dispose()
    {
        if (handle.IsDisposed)
        {
            return;
        }

        watch?.Dispose();
        IndexedDbInterop.Close(handle.Id);
        handle.Dispose();
    }
}

internal sealed class BrowserIndexedDbTransaction : IIndexedDbTransaction, IIndexedDbScope
{
    private readonly BrowserHandle handle;
    private readonly CancellationToken cancellationToken;
    private readonly CancellationTokenRegistration cancellation;
    private bool committed;

    public BrowserIndexedDbTransaction(int id, IndexedDbMode mode, CancellationToken cancellationToken)
    {
        handle = new BrowserHandle(id);
        Mode = mode;
        this.cancellationToken = cancellationToken;
        if (cancellationToken.CanBeCanceled)
        {
            cancellation = cancellationToken.Register(static state => ((BrowserIndexedDbTransaction)state!).Abort(), this);
        }
    }

    public IndexedDbMode Mode { get; }

    public int Id
    {
        get
        {
            handle.ThrowIfDisposed();
            return handle.Id;
        }
    }

    public IIndexedDbStore Store(string name)
    {
        Guard.NotNull(name, nameof(name));
        return new BrowserIndexedDbRawStore(this, name);
    }

    public IIndexedDbStore<T> Store<T>(string name, BrowserJsonTypeInfo<T> typeInfo)
    {
        Guard.NotNull(name, nameof(name));
        Guard.NotNull(typeInfo, nameof(typeInfo));
        return new BrowserIndexedDbStore<T>(this, name, string.Empty, new BrowserJsonIndexedDbCodec<T>(typeInfo));
    }

    public IIndexedDbStore<T> Store<T>(string name, JsonTypeInfo<T> typeInfo)
    {
        Guard.NotNull(name, nameof(name));
        Guard.NotNull(typeInfo, nameof(typeInfo));
        return new BrowserIndexedDbStore<T>(this, name, string.Empty, new SystemTextJsonIndexedDbCodec<T>(typeInfo));
    }

    public async Task CommitAsync()
    {
        var id = Id;
        committed = true;
        BrowserResult.ThrowIfError(await IndexedDbInterop.Commit(id).ConfigureAwait(false), cancellationToken);
    }

    public void Dispose()
    {
        if (handle.IsDisposed)
        {
            return;
        }

        if (!committed)
        {
            IndexedDbInterop.Abort(handle.Id);
        }

        cancellation.Dispose();
        handle.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return default;
    }

    private void Abort()
    {
        if (!handle.IsDisposed)
        {
            IndexedDbInterop.Abort(handle.Id);
        }
    }
}

internal sealed class BrowserIndexedDbUpgrade(BrowserHandle transaction, int oldVersion, int newVersion) : IIndexedDbUpgrade, IIndexedDbScope
{
    public int OldVersion => oldVersion;

    public int NewVersion => newVersion;

    public int Id
    {
        get
        {
            transaction.ThrowIfDisposed();
            return transaction.Id;
        }
    }

    public IReadOnlyList<string> StoreNames => IndexedDbInterop.UpgradeStoreNames(Id);

    public IIndexedDbStoreSchema CreateStore(string name, string? keyPath = null, bool autoIncrement = false)
    {
        Guard.NotNull(name, nameof(name));
        BrowserResult.ThrowIfError(IndexedDbInterop.CreateStore(Id, name, keyPath, autoIncrement));
        return new BrowserIndexedDbStoreSchema(this, name);
    }

    public IIndexedDbStoreSchema Schema(string name)
    {
        Guard.NotNull(name, nameof(name));
        if (Array.IndexOf(IndexedDbInterop.UpgradeStoreNames(Id), name) < 0)
        {
            throw new BrowserException(BrowserError.NotFound, "The database has no store named '" + name + "'.");
        }

        return new BrowserIndexedDbStoreSchema(this, name);
    }

    public void DeleteStore(string name)
    {
        Guard.NotNull(name, nameof(name));
        BrowserResult.ThrowIfError(IndexedDbInterop.DeleteStore(Id, name));
    }

    public IIndexedDbStore Store(string name)
    {
        Guard.NotNull(name, nameof(name));
        return new BrowserIndexedDbRawStore(this, name);
    }

    public IIndexedDbStore<T> Store<T>(string name, BrowserJsonTypeInfo<T> typeInfo)
    {
        Guard.NotNull(name, nameof(name));
        Guard.NotNull(typeInfo, nameof(typeInfo));
        return new BrowserIndexedDbStore<T>(this, name, string.Empty, new BrowserJsonIndexedDbCodec<T>(typeInfo));
    }

    public IIndexedDbStore<T> Store<T>(string name, JsonTypeInfo<T> typeInfo)
    {
        Guard.NotNull(name, nameof(name));
        Guard.NotNull(typeInfo, nameof(typeInfo));
        return new BrowserIndexedDbStore<T>(this, name, string.Empty, new SystemTextJsonIndexedDbCodec<T>(typeInfo));
    }
}

internal sealed class BrowserIndexedDbStoreSchema(IIndexedDbScope scope, string name) : IIndexedDbStoreSchema
{
    public string Name => name;

    public string? KeyPath => IndexedDbInterop.StoreKeyPath(scope.Id, name);

    public bool AutoIncrement => IndexedDbInterop.StoreAutoIncrement(scope.Id, name) != 0;

    public IReadOnlyList<string> IndexNames => IndexedDbInterop.IndexNames(scope.Id, name);

    public void CreateIndex(string name, string keyPath, bool unique = false, bool multiEntry = false)
    {
        Guard.NotNull(name, nameof(name));
        Guard.NotNull(keyPath, nameof(keyPath));
        BrowserResult.ThrowIfError(IndexedDbInterop.CreateIndex(scope.Id, Name, name, keyPath, unique ? 1 : 0, multiEntry ? 1 : 0));
    }

    public void DeleteIndex(string name)
    {
        Guard.NotNull(name, nameof(name));
        BrowserResult.ThrowIfError(IndexedDbInterop.DeleteIndex(scope.Id, Name, name));
    }
}
