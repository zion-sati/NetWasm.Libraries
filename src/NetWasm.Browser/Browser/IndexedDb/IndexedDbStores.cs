// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.Browser.Interop;

namespace NetWasm.Browser;

/// <summary>What a store's requests run in: a transaction or an upgrade.</summary>
internal interface IIndexedDbScope
{
    /// <summary>The transaction handle; throws <see cref="ObjectDisposedException"/> once it is released.</summary>
    int Id { get; }
}

/// <summary>A typed store, or one of its indexes (when <c>index</c> is not empty).</summary>
internal sealed class BrowserIndexedDbStore<T>(IIndexedDbScope scope, string store, string index, IndexedDbCodec<T> codec)
    : IIndexedDbStore<T>
{
    private const int BatchSize = 64;

    public string Name => index.Length == 0 ? store : index;

    public async Task<T?> GetAsync(IndexedDbKey key)
    {
        IndexedDbInterop.Key(key, out var text, out var numbers);
        return codec.TakeOne(await codec.Get(scope.Id, store, index, text, numbers).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<T>> GetAllAsync(IndexedDbKeyRange? range = null, int? limit = null)
    {
        IndexedDbInterop.Range(range, out var text, out var numbers);
        return codec.TakeMany(await codec.GetAll(scope.Id, store, index, text, numbers, IndexedDbLimits.Of(limit)).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<IndexedDbKey>> GetAllKeysAsync(IndexedDbKeyRange? range = null, int? limit = null)
    {
        IndexedDbInterop.Range(range, out var text, out var numbers);
        return IndexedDbInterop.TakeKeys(await IndexedDbInterop.GetAllKeys(scope.Id, store, index, text, numbers, IndexedDbLimits.Of(limit)).ConfigureAwait(false));
    }

    public async Task<int> CountAsync(IndexedDbKeyRange? range = null)
    {
        IndexedDbInterop.Range(range, out var text, out var numbers);
        return BrowserResult.TakeInt32(await IndexedDbInterop.Count(scope.Id, store, index, text, numbers).ConfigureAwait(false));
    }

    public async IAsyncEnumerable<IndexedDbEntry<T>> ReadAsync(IndexedDbKeyRange? range = null,
        IndexedDbOrder order = IndexedDbOrder.Ascending, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        IndexedDbInterop.Range(range, out var text, out var numbers);
        var cursorId = IndexedDbInterop.CursorBegin(scope.Id, store, index, text, numbers, (int)order);
        BrowserResult.ThrowIfError(cursorId, cancellationToken);
        using var cursor = new BrowserHandle(cursorId);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batchId = BrowserResult.TakeInt32(await codec.CursorNext(cursor.Id, BatchSize).ConfigureAwait(false), cancellationToken);
            IReadOnlyList<IndexedDbKey> keys;
            IReadOnlyList<IndexedDbKey> primaryKeys;
            T[] values;
            bool done;
            try
            {
                keys = IndexedDbInterop.DecodeList(IndexedDbInterop.BatchKeys(batchId), IndexedDbInterop.BatchKeyNumbers(batchId));
                primaryKeys = IndexedDbInterop.DecodeList(IndexedDbInterop.BatchPrimaryKeys(batchId), IndexedDbInterop.BatchPrimaryKeyNumbers(batchId));
                values = codec.BatchValues(batchId, keys.Count);
                done = IndexedDbInterop.BatchDone(batchId) != 0;
            }
            finally
            {
                CoreInterop.Release(batchId);
            }

            for (var i = 0; i < keys.Count; i++)
            {
                yield return new IndexedDbEntry<T>(keys[i], primaryKeys[i], values[i]);
            }

            if (done)
            {
                yield break;
            }
        }
    }

    public async Task PutAsync(T value) =>
        IndexedDbInterop.Check(await codec.Put(scope.Id, store, string.Empty, Array.Empty<double>(), false, false, value).ConfigureAwait(false));

    public async Task PutAsync(IndexedDbKey key, T value)
    {
        IndexedDbInterop.Key(key, out var text, out var numbers);
        IndexedDbInterop.Check(await codec.Put(scope.Id, store, text, numbers, false, false, value).ConfigureAwait(false));
    }

    public async Task<IndexedDbKey> AddAsync(T value) =>
        IndexedDbInterop.TakeKey(await codec.Put(scope.Id, store, string.Empty, Array.Empty<double>(), true, true, value).ConfigureAwait(false));

    public async Task<IndexedDbKey> AddAsync(IndexedDbKey key, T value)
    {
        IndexedDbInterop.Key(key, out var text, out var numbers);
        return IndexedDbInterop.TakeKey(await codec.Put(scope.Id, store, text, numbers, true, true, value).ConfigureAwait(false));
    }

    public async Task DeleteAsync(IndexedDbKey key)
    {
        IndexedDbInterop.Key(key, out var text, out var numbers);
        IndexedDbInterop.Check(await IndexedDbInterop.Remove(scope.Id, store, text, numbers, false).ConfigureAwait(false));
    }

    public async Task DeleteAsync(IndexedDbKeyRange range)
    {
        Guard.NotNull(range, nameof(range));
        IndexedDbInterop.Range(range, out var text, out var numbers);
        IndexedDbInterop.Check(await IndexedDbInterop.Remove(scope.Id, store, text, numbers, true).ConfigureAwait(false));
    }

    public async Task ClearAsync() =>
        IndexedDbInterop.Check(await IndexedDbInterop.Clear(scope.Id, store).ConfigureAwait(false));

    public IIndexedDbReader<T> Index(string name)
    {
        Guard.NotNull(name, nameof(name));
        return new BrowserIndexedDbStore<T>(scope, store, name, codec);
    }
}

/// <summary>A store of text and bytes.</summary>
internal sealed class BrowserIndexedDbRawStore(IIndexedDbScope scope, string name) : IIndexedDbStore
{
    public string Name => name;

    public async Task PutAsync(IndexedDbKey key, string value)
    {
        Guard.NotNull(value, nameof(value));
        IndexedDbInterop.Key(key, out var text, out var numbers);
        IndexedDbInterop.Check(await IndexedDbInterop.PutText(scope.Id, name, text, numbers, IndexedDbInterop.Text, value, false, false).ConfigureAwait(false));
    }

    public async Task PutAsync(IndexedDbKey key, ReadOnlyMemory<byte> value)
    {
        IndexedDbInterop.Key(key, out var text, out var numbers);
        IndexedDbInterop.Check(await IndexedDbInterop.PutBytes(scope.Id, name, text, numbers, value.ToArray(), false, false).ConfigureAwait(false));
    }

    public async Task<IndexedDbKey> AddAsync(string value)
    {
        Guard.NotNull(value, nameof(value));
        return IndexedDbInterop.TakeKey(await IndexedDbInterop.PutText(scope.Id, name, string.Empty, Array.Empty<double>(), IndexedDbInterop.Text, value, true, true).ConfigureAwait(false));
    }

    public async Task<IndexedDbKey> AddAsync(ReadOnlyMemory<byte> value) =>
        IndexedDbInterop.TakeKey(await IndexedDbInterop.PutBytes(scope.Id, name, string.Empty, Array.Empty<double>(), value.ToArray(), true, true).ConfigureAwait(false));

    public async Task<string?> GetStringAsync(IndexedDbKey key)
    {
        IndexedDbInterop.Key(key, out var text, out var numbers);
        return BrowserResult.TakeNullableString(await IndexedDbInterop.Get(scope.Id, name, string.Empty, text, numbers, IndexedDbInterop.Text).ConfigureAwait(false));
    }

    public async Task<byte[]?> GetBytesAsync(IndexedDbKey key)
    {
        IndexedDbInterop.Key(key, out var text, out var numbers);
        var result = await IndexedDbInterop.Get(scope.Id, name, string.Empty, text, numbers, IndexedDbInterop.Bytes).ConfigureAwait(false);
        return result == 0 ? null : BrowserResult.TakeBytes(result);
    }

    public async Task<IReadOnlyList<IndexedDbKey>> GetAllKeysAsync(IndexedDbKeyRange? range = null, int? limit = null)
    {
        IndexedDbInterop.Range(range, out var text, out var numbers);
        return IndexedDbInterop.TakeKeys(await IndexedDbInterop.GetAllKeys(scope.Id, name, string.Empty, text, numbers, IndexedDbLimits.Of(limit)).ConfigureAwait(false));
    }

    public async Task<int> CountAsync(IndexedDbKeyRange? range = null)
    {
        IndexedDbInterop.Range(range, out var text, out var numbers);
        return BrowserResult.TakeInt32(await IndexedDbInterop.Count(scope.Id, name, string.Empty, text, numbers).ConfigureAwait(false));
    }

    public async Task DeleteAsync(IndexedDbKey key)
    {
        IndexedDbInterop.Key(key, out var text, out var numbers);
        IndexedDbInterop.Check(await IndexedDbInterop.Remove(scope.Id, name, text, numbers, false).ConfigureAwait(false));
    }

    public async Task DeleteAsync(IndexedDbKeyRange range)
    {
        Guard.NotNull(range, nameof(range));
        IndexedDbInterop.Range(range, out var text, out var numbers);
        IndexedDbInterop.Check(await IndexedDbInterop.Remove(scope.Id, name, text, numbers, true).ConfigureAwait(false));
    }

    public async Task ClearAsync() =>
        IndexedDbInterop.Check(await IndexedDbInterop.Clear(scope.Id, name).ConfigureAwait(false));
}

internal static class IndexedDbLimits
{
    /// <summary>A request's limit: 0 for none.</summary>
    public static int Of(int? limit)
    {
        if (limit is int value && value <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), "A limit is positive; pass null for none.");
        }

        return limit ?? 0;
    }
}
