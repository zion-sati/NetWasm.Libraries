// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Threading;

namespace NetWasm.Browser.Interop;

/// <summary>
/// Reads the results of JavaScript calls that follow the NetWasm.Browser convention: the JavaScript side returns
/// <c>runtime.ok(value)</c> or <c>runtime.fail(error)</c> (see <c>shared.mjs</c>) instead of throwing, because an
/// error thrown across the boundary reaches C# without its name or message.
/// </summary>
/// <remarks>
/// A result is an <see cref="int"/>: <c>0</c> is success with no value, a positive result is success with a value
/// waiting in a slot, and a negative result is an error. Each <c>Take</c> method reads its value once and frees the
/// slot; call <see cref="Drop"/> for a value you don't need, so the slot is freed.
/// </remarks>
public static class BrowserResult
{
    /// <summary>Whether <paramref name="result"/> is an error.</summary>
    public static bool IsError(int result) => result < 0;

    /// <summary>Throws the .NET exception for <paramref name="result"/> if it is an error.</summary>
    /// <param name="result">The result of the JavaScript call.</param>
    /// <param name="cancellationToken">The caller's token: when it is cancelled, an abort surfaces as
    /// <see cref="OperationCanceledException"/> for that token.</param>
    public static void ThrowIfError(int result, CancellationToken cancellationToken = default)
    {
        if (result < 0)
        {
            throw ToException(result, cancellationToken);
        }
    }

    /// <summary>The .NET exception for an error <paramref name="result"/>; reads and frees its message.</summary>
    public static Exception ToException(int result, CancellationToken cancellationToken = default)
    {
        if (result >= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(result), "The result is not an error.");
        }

        var encoded = -result;
        var error = (BrowserError)(encoded & 0xFF);
        var message = CoreInterop.TakeString(encoded >> 8);
        return BrowserErrors.Create(error, message, cancellationToken);
    }

    /// <summary>Checks <paramref name="result"/> and frees any value it carries.</summary>
    public static void Drop(int result, CancellationToken cancellationToken = default)
    {
        ThrowIfError(result, cancellationToken);
        if (result > 0)
        {
            CoreInterop.Drop(result);
        }
    }

    /// <summary>The string value of <paramref name="result"/>; empty for no value.</summary>
    public static string TakeString(int result, CancellationToken cancellationToken = default)
    {
        ThrowIfError(result, cancellationToken);
        return result == 0 ? string.Empty : CoreInterop.TakeString(result);
    }

    /// <summary>The string value of <paramref name="result"/>; <see langword="null"/> for no value or a JavaScript
    /// <c>null</c>.</summary>
    public static string? TakeNullableString(int result, CancellationToken cancellationToken = default)
    {
        ThrowIfError(result, cancellationToken);
        return result == 0 ? null : CoreInterop.TakeNullableString(result);
    }

    /// <summary>The byte array value of <paramref name="result"/>; empty for no value.</summary>
    public static byte[] TakeBytes(int result, CancellationToken cancellationToken = default)
    {
        ThrowIfError(result, cancellationToken);
        return result == 0 ? Array.Empty<byte>() : CoreInterop.TakeBytes(result);
    }

    /// <summary>The number value of <paramref name="result"/>; 0 for no value.</summary>
    public static double TakeDouble(int result, CancellationToken cancellationToken = default)
    {
        ThrowIfError(result, cancellationToken);
        return result == 0 ? 0 : CoreInterop.TakeDouble(result);
    }

    /// <summary>The 32-bit integer value of <paramref name="result"/>; 0 for no value.</summary>
    public static int TakeInt32(int result, CancellationToken cancellationToken = default)
    {
        ThrowIfError(result, cancellationToken);
        return result == 0 ? 0 : CoreInterop.TakeInt32(result);
    }

    /// <summary>The number array value of <paramref name="result"/>; empty for no value.</summary>
    public static double[] TakeDoubles(int result, CancellationToken cancellationToken = default)
    {
        ThrowIfError(result, cancellationToken);
        return result == 0 ? Array.Empty<double>() : CoreInterop.TakeDoubles(result);
    }

    /// <summary>The string array value of <paramref name="result"/>; empty for no value.</summary>
    public static string[] TakeStrings(int result, CancellationToken cancellationToken = default)
    {
        ThrowIfError(result, cancellationToken);
        return result == 0 ? Array.Empty<string>() : CoreInterop.TakeStrings(result);
    }
}
