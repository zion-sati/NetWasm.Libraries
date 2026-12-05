// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace NetWasm.Browser;

/// <summary>JSON values in an <see cref="IKeyValueStorage"/>, with System.Text.Json source-generated metadata or a
/// generated <see cref="BrowserJsonContext"/>'s.</summary>
public static class KeyValueStorageExtensions
{
    /// <summary>The value of <paramref name="key"/> read as JSON; <see langword="default"/> when absent.</summary>
    public static T? GetItem<T>(this IKeyValueStorage storage, string key, JsonTypeInfo<T> typeInfo)
    {
        Guard.NotNull(storage, nameof(storage));
        Guard.NotNull(typeInfo, nameof(typeInfo));
        var json = storage.GetItem(key);
        return json is null ? default : JsonSerializer.Deserialize(json, typeInfo);
    }

    /// <summary>Sets <paramref name="key"/> to <paramref name="value"/> as JSON.</summary>
    public static void SetItem<T>(this IKeyValueStorage storage, string key, T value, JsonTypeInfo<T> typeInfo)
    {
        Guard.NotNull(storage, nameof(storage));
        Guard.NotNull(typeInfo, nameof(typeInfo));
        storage.SetItem(key, JsonSerializer.Serialize(value, typeInfo));
    }

    /// <summary>The value of <paramref name="key"/> read as JSON; <see langword="default"/> when absent.</summary>
    public static T? GetItem<T>(this IKeyValueStorage storage, string key, BrowserJsonTypeInfo<T> typeInfo)
    {
        Guard.NotNull(storage, nameof(storage));
        var json = storage.GetItem(key);
        return json is null ? default : BrowserJson.Parse(json, typeInfo);
    }

    /// <summary>Sets <paramref name="key"/> to <paramref name="value"/> as JSON.</summary>
    public static void SetItem<T>(this IKeyValueStorage storage, string key, T value, BrowserJsonTypeInfo<T> typeInfo)
    {
        Guard.NotNull(storage, nameof(storage));
        storage.SetItem(key, BrowserJson.Stringify(value, typeInfo));
    }
}
