// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Diagnostics;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.Browser;
using NetWasm.Browser.Interop;

/// <summary>The shared runtime: results, errors, cancellation and handles, through the public contract.</summary>
internal static partial class CoreChecks
{
    private const string Module = "fixture.core";

    [JSImport("okString", Module)] internal static partial int OkString(string s);
    [JSImport("okNothing", Module)] internal static partial int OkNothing();
    [JSImport("okNull", Module)] internal static partial int OkNull();
    [JSImport("okBytes", Module)] internal static partial int OkBytes(int n);
    [JSImport("okStrings", Module)] internal static partial int OkStrings();
    [JSImport("failWith", Module)] internal static partial int FailWith(string name);
    [JSImport("failCustom", Module)] internal static partial int FailCustom();
    [JSImport("failString", Module)] internal static partial int FailString();
    [JSImport("slow", Module)] internal static partial Task<int> Slow(int ms, int abortId);
    [JSImport("keepObject", Module)] internal static partial int KeepObject();
    [JSImport("isKept", Module)] internal static partial bool IsKept(int id);
    [JSImport("liveCounts", Module)] internal static partial string LiveCounts();

    public static async Task Run(Checks c)
    {
        c.True(BrowserResult.TakeString(OkString("x")) == "v:x", "take string");
        c.True(BrowserResult.TakeString(OkNothing()).Length == 0, "no value reads as empty");
        c.True(BrowserResult.TakeNullableString(OkNull()) is null, "null reads as null");
        var bytes = BrowserResult.TakeBytes(OkBytes(3));
        c.True(bytes.Length == 3 && bytes[0] == 1 && bytes[2] == 3, "take bytes");
        var strings = BrowserResult.TakeStrings(OkStrings());
        c.True(strings.Length == 2 && strings[1] == "b", "take strings");

        c.Throws<OperationCanceledException>(() => BrowserResult.ThrowIfError(FailWith("AbortError")), "AbortError");
        c.Throws<TimeoutException>(() => BrowserResult.ThrowIfError(FailWith("TimeoutError")), "TimeoutError");
        c.Throws<UnauthorizedAccessException>(() => BrowserResult.ThrowIfError(FailWith("NotAllowedError")), "NotAllowedError",
            e => e.Message == "m:NotAllowedError");
        c.Throws<UnauthorizedAccessException>(() => BrowserResult.ThrowIfError(FailWith("SecurityError")), "SecurityError");
        c.Throws<PlatformNotSupportedException>(() => BrowserResult.ThrowIfError(FailWith("NotSupportedError")), "NotSupportedError");
        c.Throws<BrowserException>(() => BrowserResult.ThrowIfError(FailWith("QuotaExceededError")), "QuotaExceededError",
            e => e.Error == BrowserError.QuotaExceeded && e.ErrorName == "QuotaExceededError" && e.Message == "m:QuotaExceededError");
        c.Throws<BrowserException>(() => BrowserResult.ThrowIfError(FailCustom()), "unknown error name",
            e => e.Error == BrowserError.Unknown && e.Message == "CustomError: m:CustomError");
        c.Throws<BrowserException>(() => BrowserResult.ThrowIfError(FailString()), "thrown string",
            e => e.Error == BrowserError.Unknown && e.Message == "plain");

        using (var cts = new CancellationTokenSource(50))
        {
            var sw = Stopwatch.StartNew();
            using var signal = BrowserAbortSignal.From(cts.Token);
            var result = await Slow(5000, signal.Id);
            c.Throws<OperationCanceledException>(() => BrowserResult.ThrowIfError(result, cts.Token), "cancel in flight",
                e => e.CancellationToken == cts.Token);
            c.True(sw.ElapsedMilliseconds < 2000, "cancel in flight returns within 2 seconds");
        }

        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel();
            using var signal = BrowserAbortSignal.From(cts.Token);
            var result = await Slow(5000, signal.Id);
            c.Throws<OperationCanceledException>(() => BrowserResult.ThrowIfError(result, cts.Token), "already cancelled");
        }

        using (var cts = new CancellationTokenSource())
        {
            using var signal = BrowserAbortSignal.From(cts.Token);
            c.True(BrowserResult.TakeInt32(await Slow(10, signal.Id)) == 10, "never cancelled completes");
        }

        var none = BrowserAbortSignal.From(CancellationToken.None);
        c.True(none.Id == 0 && ReferenceEquals(none, BrowserAbortSignal.None), "no token, no signal");
        c.True(BrowserResult.TakeInt32(await Slow(5, none.Id)) == 5, "no signal completes");

        var handle = new BrowserHandle(BrowserResult.TakeInt32(KeepObject()));
        c.True(IsKept(handle.Id), "handle kept");
        handle.Dispose();
        c.True(!IsKept(handle.Id) && handle.IsDisposed, "handle released");
        handle.Dispose();
        c.Throws<ObjectDisposedException>(handle.ThrowIfDisposed, "disposed handle throws");

        c.True(LiveCounts() == "0,0", "no slots or handles left: " + LiveCounts());
    }
}
