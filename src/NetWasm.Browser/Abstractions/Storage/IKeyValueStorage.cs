// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Collections.Generic;

namespace NetWasm.Browser;

/// <summary>A string key-value store, such as <c>localStorage</c> or <c>sessionStorage</c>. The JSON helpers are in
/// <see cref="KeyValueStorageExtensions"/>.</summary>
/// <remarks>Workers have neither store: there <see cref="IsAvailable"/> is <see langword="false"/> and the other
/// members throw <see cref="System.PlatformNotSupportedException"/>.</remarks>
public interface IKeyValueStorage
{
    /// <summary>Whether the store can be used here (not in a worker, nor where the browser blocks storage).</summary>
    bool IsAvailable { get; }

    /// <summary>The number of entries.</summary>
    int Count { get; }

    /// <summary>The keys, in the store's order.</summary>
    IReadOnlyList<string> Keys { get; }

    /// <summary>The value of <paramref name="key"/>; <see langword="null"/> when absent.</summary>
    string? GetItem(string key);

    /// <summary>Sets <paramref name="key"/>. A full store throws <see cref="BrowserException"/> with
    /// <see cref="BrowserError.QuotaExceeded"/>.</summary>
    void SetItem(string key, string value);

    /// <summary>Removes <paramref name="key"/>; returns whether it was present.</summary>
    bool RemoveItem(string key);

    /// <summary>Whether <paramref name="key"/> is present.</summary>
    bool ContainsKey(string key);

    /// <summary>Removes every entry.</summary>
    void Clear();
}
