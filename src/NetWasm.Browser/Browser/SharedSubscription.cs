// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices.JavaScript;

namespace NetWasm.Browser;

/// <summary>
/// One JavaScript listener behind a C# event: attached when the first handler is added, detached when the last is
/// removed. The listener reports an <see cref="int"/>; <see cref="Latest"/> keeps the last value it reported.
/// </summary>
internal sealed class SharedSubscription
{
    private readonly Func<Action<int>, JSSubscription> subscribe;
    private readonly object sender;
    private JSSubscription? subscription;
    private EventHandler? handlers;

    public SharedSubscription(object sender, Func<Action<int>, JSSubscription> subscribe)
    {
        this.sender = sender;
        this.subscribe = subscribe;
    }

    public bool IsAttached => subscription is not null;

    public int Latest { get; private set; }

    public void Add(EventHandler? handler)
    {
        if (handler is null)
        {
            return;
        }

        handlers += handler;
        subscription ??= subscribe(OnValue);
    }

    public void Remove(EventHandler? handler)
    {
        if (handler is null)
        {
            return;
        }

        handlers -= handler;
        if (handlers is null && subscription is not null)
        {
            subscription.Dispose();
            subscription = null;
        }
    }

    /// <summary>Drops every handler and detaches the listener.</summary>
    public void Detach()
    {
        handlers = null;
        subscription?.Dispose();
        subscription = null;
    }

    private void OnValue(int value)
    {
        Latest = value;
        handlers?.Invoke(sender, EventArgs.Empty);
    }
}
