// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;

namespace NetWasm.Browser;

/// <summary>Imports from <c>NetWasm.Browser.files</c> (<c>build/js/files.mjs</c>).</summary>
internal static partial class FilesInterop
{
    private const string Module = "NetWasm.Browser.files";

    [JSImport("supported", Module)] internal static partial int Supported();
    [JSImport("pick", Module)] internal static partial Task<int> Pick(bool multiple, string accept, int abortId);
    [JSImport("fromDataTransfer", Module)] internal static partial double[] FromDataTransfer(JSObject dataTransfer);
    [JSImport("fromFile", Module)] internal static partial int FromFile(JSObject file);
    [JSImport("toFile", Module)] internal static partial JSObject? ToFile(int id);
    [JSImport("share", Module)] internal static partial int Share(int id);
    [JSImport("shareToken", Module)] internal static partial string ShareToken(int id);
    [JSImport("stopSharing", Module)] internal static partial void StopSharing(int id);
    [JSImport("receive", Module)] internal static partial Task<int> Receive(string token, int abortId);
    [JSImport("name", Module)] internal static partial string Name(int id);
    [JSImport("type", Module)] internal static partial string Type(int id);
    [JSImport("size", Module)] internal static partial double Size(int id);
    [JSImport("lastModified", Module)] internal static partial double LastModified(int id);
    [JSImport("readAll", Module)] internal static partial Task<int> ReadAll(int id);
    [JSImport("readText", Module)] internal static partial Task<int> ReadText(int id);

    [JSImport("readSlice", Module)]
    internal static partial Task<int> ReadSlice(int id, double offset, [JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> buffer);

    [JSImport("save", Module)] internal static partial Task<int> Save(string name, byte[] bytes, string contentType, bool usePicker);
    [JSImport("openWriter", Module)] internal static partial Task<int> OpenWriter(string name, string contentType, bool usePicker);

    [JSImport("writeChunk", Module)]
    internal static partial Task<int> WriteChunk(int id, [JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> chunk);

    [JSImport("closeWriter", Module)] internal static partial Task<int> CloseWriter(int id, bool commit);
}
