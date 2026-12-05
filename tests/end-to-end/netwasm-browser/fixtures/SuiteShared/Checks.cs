// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;

/// <summary>Collects failed expectations; the suite reports them all at once.</summary>
internal sealed class Checks
{
    private readonly List<string> failures = new();

    public void True(bool condition, string what)
    {
        if (!condition)
        {
            failures.Add(what);
        }
    }

    public void Throws<TException>(Action action, string what, Func<TException, bool>? also = null)
        where TException : Exception
    {
        try
        {
            action();
            failures.Add(what + ": no exception");
        }
        catch (TException e) when (also is null || also(e))
        {
        }
        catch (Exception e)
        {
            failures.Add(what + ": wrong exception " + e.GetType().Name + (e is NetWasm.Browser.BrowserException b ? "(" + b.Error + ")" : "") + ": " + e.Message);
        }
    }

    public async System.Threading.Tasks.Task ThrowsAsync<TException>(Func<System.Threading.Tasks.Task> action, string what,
        Func<TException, bool>? also = null)
        where TException : Exception
    {
        try
        {
            await action();
            failures.Add(what + ": no exception");
        }
        catch (TException e) when (also is null || also(e))
        {
        }
        catch (Exception e)
        {
            failures.Add(what + ": wrong exception " + e.GetType().Name + (e is NetWasm.Browser.BrowserException b ? "(" + b.Error + ")" : "") + ": " + e.Message);
        }
    }

    public string Report() => string.Join("; ", failures);
}
