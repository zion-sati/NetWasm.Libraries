// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.Browser.Interop;

namespace NetWasm.Browser;

// build/js/indexeddb.mjs. Results follow BrowserResult's convention; ids are handles C# releases.
internal static partial class IndexedDbInterop
{
    private const string Module = "NetWasm.Browser.indexeddb";

    public const int Text = 1;
    public const int Bytes = 2;
    public const int JsonText = 3;

    [JSImport("supported", Module)] public static partial int Supported();
    [JSImport("open", Module)] public static partial int Open(string name, int version);
    [JSImport("openStep", Module)] public static partial Task<int> OpenStep(int openId);
    [JSImport("watchOpen", Module)] public static partial JSSubscription WatchOpen(int openId, Action<int> callback);
    [JSImport("upgradeTransaction", Module)] public static partial int UpgradeTransaction(int openId);
    [JSImport("upgradeFinished", Module)] public static partial void UpgradeFinished(int openId);
    [JSImport("abortUpgrade", Module)] public static partial void AbortUpgrade(int openId);
    [JSImport("openDatabase", Module)] public static partial int OpenDatabase(int openId);
    [JSImport("watchDatabase", Module)] public static partial JSSubscription WatchDatabase(int dbId, Action<int> callback);
    [JSImport("storeNames", Module)] public static partial string[] StoreNames(int dbId);
    [JSImport("isClosed", Module)] public static partial int IsClosed(int dbId);
    [JSImport("close", Module)] public static partial void Close(int dbId);
    [JSImport("deleteDatabase", Module)] public static partial Task<int> DeleteDatabase(string name);
    [JSImport("databaseNames", Module)] public static partial Task<int> DatabaseNames();

    [JSImport("begin", Module)] public static partial int Begin(int dbId, string[] stores, int mode);
    [JSImport("commit", Module)] public static partial Task<int> Commit(int txId);
    [JSImport("abort", Module)] public static partial void Abort(int txId);

    [JSImport("createStore", Module)] public static partial int CreateStore(int txId, string name, string? keyPath, bool autoIncrement);
    [JSImport("deleteStore", Module)] public static partial int DeleteStore(int txId, string name);
    [JSImport("upgradeStoreNames", Module)] public static partial string[] UpgradeStoreNames(int txId);
    [JSImport("storeKeyPath", Module)] public static partial string? StoreKeyPath(int txId, string name);
    [JSImport("storeAutoIncrement", Module)] public static partial int StoreAutoIncrement(int txId, string name);
    [JSImport("indexNames", Module)] public static partial string[] IndexNames(int txId, string name);
    [JSImport("createIndex", Module)] public static partial int CreateIndex(int txId, string store, string name, string keyPath, int unique, int multiEntry);
    [JSImport("deleteIndex", Module)] public static partial int DeleteIndex(int txId, string store, string name);

    [JSImport("putText", Module)] public static partial Task<int> PutText(int txId, string name, string keyText, double[] keyNumbers, int mode, string value, bool add, bool wantKey);
    [JSImport("putBytes", Module)] public static partial Task<int> PutBytes(int txId, string name, string keyText, double[] keyNumbers, byte[] value, bool add, bool wantKey);
    [JSImport("get", Module)] public static partial Task<int> Get(int txId, string name, string index, string keyText, double[] keyNumbers, int mode);
    [JSImport("getAll", Module)] public static partial Task<int> GetAll(int txId, string name, string index, string rangeText, double[] rangeNumbers, int limit, int mode);
    [JSImport("getAllKeys", Module)] public static partial Task<int> GetAllKeys(int txId, string name, string index, string rangeText, double[] rangeNumbers, int limit);
    [JSImport("count", Module)] public static partial Task<int> Count(int txId, string name, string index, string rangeText, double[] rangeNumbers);
    [JSImport("remove", Module)] public static partial Task<int> Remove(int txId, string name, string keyText, double[] keyNumbers, bool isRange);
    [JSImport("clear", Module)] public static partial Task<int> Clear(int txId, string name);

    [JSImport("cursorBegin", Module)] public static partial int CursorBegin(int txId, string name, string index, string rangeText, double[] rangeNumbers, int order);
    [JSImport("cursorNext", Module)] public static partial Task<int> CursorNext(int cursorId, int count, int mode);
    [JSImport("batchKeys", Module)] public static partial string BatchKeys(int id);
    [JSImport("batchKeyNumbers", Module)] public static partial double[] BatchKeyNumbers(int id);
    [JSImport("batchPrimaryKeys", Module)] public static partial string BatchPrimaryKeys(int id);
    [JSImport("batchPrimaryKeyNumbers", Module)] public static partial double[] BatchPrimaryKeyNumbers(int id);
    [JSImport("batchValues", Module)] public static partial string[] BatchValues(int id);
    [JSImport("batchDone", Module)] public static partial int BatchDone(int id);

    [JSImport("keyText", Module)] private static partial string KeyText(int id);
    [JSImport("keyNumbers", Module)] private static partial double[] KeyNumbers(int id);

    /// <summary>A key in the form it crosses in.</summary>
    public static void Key(IndexedDbKey key, out string text, out double[] numbers)
    {
        var list = new List<double>();
        text = key.Encode(list);
        numbers = list.ToArray();
    }

    /// <summary>A range in the form it crosses in; empty for no range.</summary>
    public static void Range(IndexedDbKeyRange? range, out string text, out double[] numbers)
    {
        if (range is null)
        {
            text = string.Empty;
            numbers = Array.Empty<double>();
            return;
        }

        var list = new List<double>();
        text = range.Encode(list);
        numbers = list.ToArray();
    }

    /// <summary>The key a result holds (a key handle), releasing it.</summary>
    public static IndexedDbKey TakeKey(int result)
    {
        var id = BrowserResult.TakeInt32(result);
        try
        {
            var position = 0;
            var index = 0;
            return IndexedDbKey.Decode(KeyText(id), KeyNumbers(id), ref position, ref index);
        }
        finally
        {
            CoreInterop.Release(id);
        }
    }

    /// <summary>The keys a result holds (a key-list handle), releasing it.</summary>
    public static IReadOnlyList<IndexedDbKey> TakeKeys(int result)
    {
        var id = BrowserResult.TakeInt32(result);
        try
        {
            return DecodeList(KeyText(id), KeyNumbers(id));
        }
        finally
        {
            CoreInterop.Release(id);
        }
    }

    /// <summary>Keys encoded as one array key.</summary>
    public static IReadOnlyList<IndexedDbKey> DecodeList(string text, double[] numbers)
    {
        var position = 0;
        var index = 0;
        return IndexedDbKey.Decode(text, numbers, ref position, ref index).AsArray();
    }

    /// <summary>Checks <paramref name="result"/> and frees any value it carries.</summary>
    public static void Check(int result) => BrowserResult.Drop(result);
}
