// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using NetWasm.Browser.Interop;

namespace NetWasm.Browser;

/// <summary>How a typed store's values cross: the requests that write and read them, and how their results are
/// read.</summary>
internal abstract class IndexedDbCodec<T>
{
    public abstract Task<int> Put(int txId, string store, string keyText, double[] keyNumbers, bool add, bool wantKey, T value);

    public abstract Task<int> Get(int txId, string store, string index, string keyText, double[] keyNumbers);

    /// <summary>The value a get result holds; <see langword="default"/> for none.</summary>
    public abstract T? TakeOne(int result);

    public abstract Task<int> GetAll(int txId, string store, string index, string rangeText, double[] rangeNumbers, int limit);

    public abstract IReadOnlyList<T> TakeMany(int result);

    public abstract Task<int> CursorNext(int cursorId, int count);

    /// <summary>The values of cursor batch <paramref name="batchId"/>, which stays held.</summary>
    public abstract T[] BatchValues(int batchId, int count);
}

/// <summary>Values in browser JSON columns (build/js/indexeddb-json.mjs): the browser builds and flattens the objects,
/// so no JSON text is written or parsed.</summary>
internal sealed class BrowserJsonIndexedDbCodec<T>(BrowserJsonTypeInfo<T> typeInfo) : IndexedDbCodec<T>
{
    public override Task<int> Put(int txId, string store, string keyText, double[] keyNumbers, bool add, bool wantKey, T value)
    {
        var writer = new BrowserJsonWriter();
        typeInfo.Write(writer, value);
        return IndexedDbJsonInterop.Put(txId, store, keyText, keyNumbers, add, wantKey, typeInfo.Schema, writer.PackedText(), writer.Lengths(),
            writer.Numbers(), writer.Shape());
    }

    public override Task<int> Get(int txId, string store, string index, string keyText, double[] keyNumbers) =>
        IndexedDbJsonInterop.Get(txId, store, index, keyText, keyNumbers, typeInfo.Schema);

    public override T? TakeOne(int result)
    {
        var id = BrowserResult.TakeInt32(result);
        if (id == 0)
        {
            return default;
        }

        try
        {
            return typeInfo.Read(BrowserJson.ReadColumns(id));
        }
        finally
        {
            CoreInterop.Release(id);
        }
    }

    public override Task<int> GetAll(int txId, string store, string index, string rangeText, double[] rangeNumbers, int limit) =>
        IndexedDbJsonInterop.GetAll(txId, store, index, rangeText, rangeNumbers, limit, typeInfo.Schema);

    public override IReadOnlyList<T> TakeMany(int result)
    {
        var id = BrowserResult.TakeInt32(result);
        try
        {
            return BatchValues(id, IndexedDbJsonInterop.ValueCount(id));
        }
        finally
        {
            CoreInterop.Release(id);
        }
    }

    public override Task<int> CursorNext(int cursorId, int count) => IndexedDbJsonInterop.CursorNext(cursorId, count, typeInfo.Schema);

    public override T[] BatchValues(int batchId, int count)
    {
        var reader = BrowserJson.ReadColumns(batchId);
        var values = new T[count];
        for (var i = 0; i < count; i++)
        {
            values[i] = typeInfo.Read(reader);
        }

        return values;
    }
}

/// <summary>Values as System.Text.Json text, which the browser parses into objects to store and writes back to
/// read.</summary>
internal sealed class SystemTextJsonIndexedDbCodec<T>(JsonTypeInfo<T> typeInfo) : IndexedDbCodec<T>
{
    public override Task<int> Put(int txId, string store, string keyText, double[] keyNumbers, bool add, bool wantKey, T value) =>
        IndexedDbInterop.PutText(txId, store, keyText, keyNumbers, IndexedDbInterop.JsonText,
            JsonSerializer.Serialize(value, typeInfo), add, wantKey);

    public override Task<int> Get(int txId, string store, string index, string keyText, double[] keyNumbers) =>
        IndexedDbInterop.Get(txId, store, index, keyText, keyNumbers, IndexedDbInterop.JsonText);

    public override T? TakeOne(int result)
    {
        var text = BrowserResult.TakeNullableString(result);
        return text is null ? default : JsonSerializer.Deserialize(text, typeInfo);
    }

    public override Task<int> GetAll(int txId, string store, string index, string rangeText, double[] rangeNumbers, int limit) =>
        IndexedDbInterop.GetAll(txId, store, index, rangeText, rangeNumbers, limit, IndexedDbInterop.JsonText);

    public override IReadOnlyList<T> TakeMany(int result) => Parse(BrowserResult.TakeStrings(result));

    public override Task<int> CursorNext(int cursorId, int count) =>
        IndexedDbInterop.CursorNext(cursorId, count, IndexedDbInterop.JsonText);

    public override T[] BatchValues(int batchId, int count) => Parse(IndexedDbInterop.BatchValues(batchId));

    private T[] Parse(string[] texts)
    {
        var values = new T[texts.Length];
        for (var i = 0; i < texts.Length; i++)
        {
            values[i] = JsonSerializer.Deserialize(texts[i], typeInfo)!;
        }

        return values;
    }
}

// build/js/indexeddb-json.mjs.
internal static partial class IndexedDbJsonInterop
{
    private const string Module = "NetWasm.Browser.indexeddb-json";

    [JSImport("put", Module)] public static partial Task<int> Put(int txId, string name, string keyText, double[] keyNumbers, bool add, bool wantKey, string schema, string text, int[] lengths, double[] numbers, int[] shape);
    [JSImport("get", Module)] public static partial Task<int> Get(int txId, string name, string index, string keyText, double[] keyNumbers, string schema);
    [JSImport("getAll", Module)] public static partial Task<int> GetAll(int txId, string name, string index, string rangeText, double[] rangeNumbers, int limit, string schema);
    [JSImport("cursorNext", Module)] public static partial Task<int> CursorNext(int cursorId, int count, string schema);
    [JSImport("valueCount", Module)] public static partial int ValueCount(int id);
}
