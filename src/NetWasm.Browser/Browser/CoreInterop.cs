// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices.JavaScript;

namespace NetWasm.Browser;

/// <summary>Imports from the package's <c>NetWasm.Browser.core</c> module (<c>build/js/core.mjs</c>).</summary>
/// <remarks>Primitive-only signatures are direct WebAssembly calls into JavaScript, with nothing marshalled.</remarks>
internal static partial class CoreInterop
{
    private const string Module = "NetWasm.Browser.core";

    [JSImport("realm", Module)]
    internal static partial int Realm();

    [JSImport("takeString", Module)]
    internal static partial string TakeString(int slot);

    [JSImport("takeNullableString", Module)]
    internal static partial string? TakeNullableString(int slot);

    [JSImport("takeBytes", Module)]
    internal static partial byte[] TakeBytes(int slot);

    [JSImport("takeDouble", Module)]
    internal static partial double TakeDouble(int slot);

    [JSImport("takeInt32", Module)]
    internal static partial int TakeInt32(int slot);

    [JSImport("takeDoubles", Module)]
    internal static partial double[] TakeDoubles(int slot);

    [JSImport("takeStrings", Module)]
    internal static partial string[] TakeStrings(int slot);

    [JSImport("drop", Module)]
    internal static partial void Drop(int slot);

    [JSImport("release", Module)]
    internal static partial void Release(int id);

    [JSImport("createAbort", Module)]
    internal static partial int CreateAbort();

    [JSImport("abort", Module)]
    internal static partial void Abort(int id);

    [JSImport("liveSlots", Module)]
    internal static partial int LiveSlots();

    [JSImport("liveHandles", Module)]
    internal static partial int LiveHandles();
}
