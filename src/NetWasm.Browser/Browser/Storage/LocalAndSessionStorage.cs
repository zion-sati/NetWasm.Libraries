// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Collections.Generic;

namespace NetWasm.Browser;

/// <summary><c>localStorage</c>: string values kept across sessions, per origin. Pages only.</summary>
/// <remarks>Use <see cref="Default"/> where code should be testable (pass it as an <see cref="IKeyValueStorage"/>),
/// and the static members where it need not be. JSON helpers: <see cref="KeyValueStorageExtensions"/>.</remarks>
public static class LocalStorage
{
    /// <summary>The origin's local storage.</summary>
    public static IKeyValueStorage Default => WebStorage.Local;

    /// <inheritdoc cref="IKeyValueStorage.IsAvailable"/>
    public static bool IsAvailable => Default.IsAvailable;

    /// <inheritdoc cref="IKeyValueStorage.Count"/>
    public static int Count => Default.Count;

    /// <inheritdoc cref="IKeyValueStorage.Keys"/>
    public static IReadOnlyList<string> Keys => Default.Keys;

    /// <inheritdoc cref="IKeyValueStorage.GetItem"/>
    public static string? GetItem(string key) => Default.GetItem(key);

    /// <inheritdoc cref="IKeyValueStorage.SetItem"/>
    public static void SetItem(string key, string value) => Default.SetItem(key, value);

    /// <inheritdoc cref="IKeyValueStorage.RemoveItem"/>
    public static bool RemoveItem(string key) => Default.RemoveItem(key);

    /// <inheritdoc cref="IKeyValueStorage.ContainsKey"/>
    public static bool ContainsKey(string key) => Default.ContainsKey(key);

    /// <inheritdoc cref="IKeyValueStorage.Clear"/>
    public static void Clear() => Default.Clear();
}

/// <summary><c>sessionStorage</c>: string values kept for the tab's session, per origin. Pages only.</summary>
/// <remarks>Use <see cref="Default"/> where code should be testable (pass it as an <see cref="IKeyValueStorage"/>),
/// and the static members where it need not be. JSON helpers: <see cref="KeyValueStorageExtensions"/>.</remarks>
public static class SessionStorage
{
    /// <summary>The tab's session storage.</summary>
    public static IKeyValueStorage Default => WebStorage.Session;

    /// <inheritdoc cref="IKeyValueStorage.IsAvailable"/>
    public static bool IsAvailable => Default.IsAvailable;

    /// <inheritdoc cref="IKeyValueStorage.Count"/>
    public static int Count => Default.Count;

    /// <inheritdoc cref="IKeyValueStorage.Keys"/>
    public static IReadOnlyList<string> Keys => Default.Keys;

    /// <inheritdoc cref="IKeyValueStorage.GetItem"/>
    public static string? GetItem(string key) => Default.GetItem(key);

    /// <inheritdoc cref="IKeyValueStorage.SetItem"/>
    public static void SetItem(string key, string value) => Default.SetItem(key, value);

    /// <inheritdoc cref="IKeyValueStorage.RemoveItem"/>
    public static bool RemoveItem(string key) => Default.RemoveItem(key);

    /// <inheritdoc cref="IKeyValueStorage.ContainsKey"/>
    public static bool ContainsKey(string key) => Default.ContainsKey(key);

    /// <inheritdoc cref="IKeyValueStorage.Clear"/>
    public static void Clear() => Default.Clear();
}
