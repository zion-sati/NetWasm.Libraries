// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.JavaScript;
using NetWasm.Browser.Interop;

namespace NetWasm.Browser;

/// <summary><c>localStorage</c> and <c>sessionStorage</c> behind <see cref="IKeyValueStorage"/>.</summary>
internal sealed partial class WebStorage : IKeyValueStorage
{
    private const string Module = "NetWasm.Browser.storage";
    private readonly int kind;
    private readonly string name;

    private WebStorage(int kind, string name)
    {
        this.kind = kind;
        this.name = name;
    }

    public static WebStorage Local { get; } = new(1, "localStorage");

    public static WebStorage Session { get; } = new(2, "sessionStorage");

    public bool IsAvailable => Available(kind) != 0;

    public int Count => Length(Require());

    public IReadOnlyList<string> Keys => GetKeys(Require());

    public string? GetItem(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return GetItem(Require(), key);
    }

    public void SetItem(string key, string value)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);
        BrowserResult.ThrowIfError(SetItem(Require(), key, value));
    }

    public bool RemoveItem(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return RemoveItem(Require(), key) != 0;
    }

    public bool ContainsKey(string key) => GetItem(key) is not null;

    public void Clear() => ClearAll(Require());

    private int Require()
    {
        if (!IsAvailable)
        {
            throw new PlatformNotSupportedException(name + " is not available here: workers have none, and the browser may block it.");
        }

        return kind;
    }

    [JSImport("available", Module)] private static partial int Available(int kind);
    [JSImport("getItem", Module)] private static partial string? GetItem(int kind, string key);
    [JSImport("setItem", Module)] private static partial int SetItem(int kind, string key, string value);
    [JSImport("removeItem", Module)] private static partial int RemoveItem(int kind, string key);
    [JSImport("clear", Module)] private static partial void ClearAll(int kind);
    [JSImport("count", Module)] private static partial int Length(int kind);
    [JSImport("keys", Module)] private static partial string[] GetKeys(int kind);
}
