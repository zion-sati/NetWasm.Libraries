// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;

namespace NetWasm.Browser.Interop;

/// <summary>
/// Owns a JavaScript object kept in the NetWasm.Browser handle table (<c>runtime.keep(obj)</c> returns its id).
/// Disposing it releases the object. Pass <see cref="Id"/> to JavaScript, which reads the object with
/// <c>runtime.get(id)</c>.
/// </summary>
/// <remarks>
/// The package passes ids instead of <c>JSObject</c>s to asynchronous imports: on NetWasm 0.15 some asynchronous
/// imports taking a <c>JSObject</c> never complete.
/// </remarks>
public sealed class BrowserHandle : IDisposable
{
    /// <summary>Takes ownership of handle <paramref name="id"/>.</summary>
    public BrowserHandle(int id)
    {
        if (id <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id), "A handle id is positive.");
        }

        Id = id;
    }

    /// <summary>The handle id.</summary>
    public int Id { get; }

    /// <summary>Whether the handle has been released.</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>Throws <see cref="ObjectDisposedException"/> once the handle has been released.</summary>
    public void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(IsDisposed, this);

    /// <summary>Releases the JavaScript object.</summary>
    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        IsDisposed = true;
        CoreInterop.Release(Id);
    }
}
