// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;

namespace NetWasm.Browser;

/// <summary>What a transaction may do.</summary>
public enum IndexedDbMode
{
    /// <summary>Read only; several read-only transactions run at once.</summary>
    ReadOnly = 0,

    /// <summary>Read and write; read-write transactions over the same stores run one at a time.</summary>
    ReadWrite = 1,
}

/// <summary>The order a cursor reads in.</summary>
public enum IndexedDbOrder
{
    /// <summary>Keys from low to high.</summary>
    Ascending = 0,

    /// <summary>Keys from high to low.</summary>
    Descending = 1,

    /// <summary>Keys from low to high; for an index, only the first record of each index key.</summary>
    AscendingDistinct = 2,

    /// <summary>Keys from high to low; for an index, only the first record of each index key.</summary>
    DescendingDistinct = 3,
}

/// <summary>A record read by a cursor: its key (the index key, when reading an index), its primary key and its
/// value.</summary>
public readonly struct IndexedDbEntry<T>
{
    /// <summary>Creates an entry.</summary>
    public IndexedDbEntry(IndexedDbKey key, IndexedDbKey primaryKey, T value)
    {
        Key = key;
        PrimaryKey = primaryKey;
        Value = value;
    }

    /// <summary>The key: the store key, or the index key when reading an index.</summary>
    public IndexedDbKey Key { get; }

    /// <summary>The record's key in its store.</summary>
    public IndexedDbKey PrimaryKey { get; }

    /// <summary>The value.</summary>
    public T Value { get; }
}

/// <summary>How a connection behaves when other connections need it to give way.</summary>
public sealed class IndexedDbOpenOptions
{
    /// <summary>Called when another connection (another tab, or <see cref="IIndexedDb.DeleteDatabaseAsync"/>) wants
    /// to upgrade or delete the database. Without it the connection closes, so the other one can go ahead; with it,
    /// the handler decides, and should dispose the database soon.</summary>
    public Action<IIndexedDbDatabase>? OnVersionChange { get; set; }

    /// <summary>Called while older connections that have not closed hold up this open's upgrade.</summary>
    public Action? OnBlocked { get; set; }
}
