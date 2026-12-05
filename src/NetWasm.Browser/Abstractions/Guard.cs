// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Diagnostics.CodeAnalysis;

namespace NetWasm.Browser;

/// <summary>Argument and state checks that also compile for netstandard2.1, which lacks the <c>ThrowIf</c> helpers.</summary>
internal static class Guard
{
    public static void NotNull([NotNull] object? value, string name)
    {
#if NETSTANDARD2_1
        if (value is null)
        {
            throw new ArgumentNullException(name);
        }
#else
        ArgumentNullException.ThrowIfNull(value, name);
#endif
    }

    public static void NotDisposed([DoesNotReturnIf(true)] bool disposed, object instance)
    {
#if NETSTANDARD2_1
        if (disposed)
        {
            throw new ObjectDisposedException(instance.GetType().FullName);
        }
#else
        ObjectDisposedException.ThrowIf(disposed, instance);
#endif
    }
}
