// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Threading;

namespace NetWasm.Browser.Interop;

/// <summary>
/// A JavaScript <c>AbortSignal</c> that follows a <see cref="CancellationToken"/>. Pass <see cref="Id"/> to your
/// JavaScript and read the signal there with <c>runtime.signal(id)</c>; <see cref="None"/> (id 0) has no signal.
/// </summary>
public sealed class BrowserAbortSignal : IDisposable
{
    private CancellationTokenRegistration registration;
    private bool disposed;

    private BrowserAbortSignal(int id)
    {
        Id = id;
    }

    /// <summary>No signal: <c>runtime.signal(0)</c> is <c>undefined</c>.</summary>
    public static BrowserAbortSignal None { get; } = new(0);

    /// <summary>The id to pass to JavaScript.</summary>
    public int Id { get; }

    /// <summary>A signal that aborts when <paramref name="cancellationToken"/> is cancelled, at once if it already is.
    /// Returns <see cref="None"/> for a token that can never be cancelled.</summary>
    public static BrowserAbortSignal From(CancellationToken cancellationToken)
    {
        if (!cancellationToken.CanBeCanceled)
        {
            return None;
        }

        var signal = new BrowserAbortSignal(CoreInterop.CreateAbort());
        signal.registration = cancellationToken.Register(static state => CoreInterop.Abort(((BrowserAbortSignal)state!).Id), signal);
        return signal;
    }

    /// <summary>Stops following the token and releases the JavaScript controller.</summary>
    public void Dispose()
    {
        if (disposed || Id == 0)
        {
            return;
        }

        disposed = true;
        registration.Dispose();
        CoreInterop.Release(Id);
    }
}
