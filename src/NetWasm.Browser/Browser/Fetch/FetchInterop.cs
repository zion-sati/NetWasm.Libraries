// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;

namespace NetWasm.Browser;

/// <summary>Imports from <c>NetWasm.Browser.fetch</c> (<c>build/js/fetch.mjs</c>).</summary>
internal static partial class FetchInterop
{
    private const string Module = "NetWasm.Browser.fetch";

    [JSImport("send", Module)]
    internal static partial Task<int> Send(string method, string url, string[] headerPairs, int bodyKind, string? bodyText,
        byte[]? bodyBytes, string? contentType, int credentials, int mode, int cache, int redirect, string? referrerPolicy,
        bool keepAlive, int abortId);

    [JSImport("status", Module)] internal static partial int Status(int id);
    [JSImport("statusText", Module)] internal static partial string StatusText(int id);
    [JSImport("finalUrl", Module)] internal static partial string FinalUrl(int id);
    [JSImport("redirected", Module)] internal static partial int Redirected(int id);
    [JSImport("headers", Module)] internal static partial string[] Headers(int id);
    [JSImport("text", Module)] internal static partial Task<int> Text(int id, int abortId);
    [JSImport("bytes", Module)] internal static partial Task<int> Bytes(int id, int abortId);
    [JSImport("openReader", Module)] internal static partial int OpenReader(int id);

    [JSImport("readInto", Module)]
    internal static partial Task<int> ReadInto(int id, [JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> buffer, int abortId);

    [JSImport("close", Module)] internal static partial void Close(int id);
}
