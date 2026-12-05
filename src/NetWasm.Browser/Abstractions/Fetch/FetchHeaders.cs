// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections;
using System.Collections.Generic;

namespace NetWasm.Browser;

/// <summary>
/// HTTP headers, in order. Names are case-insensitive and kept in lower case, as fetch reports them; a name may
/// appear more than once.
/// </summary>
public sealed class FetchHeaders : IEnumerable<KeyValuePair<string, string>>
{
    private readonly List<KeyValuePair<string, string>> items = new();

    /// <summary>The number of header lines.</summary>
    public int Count => items.Count;

    /// <summary>The header's value, several values joined with <c>", "</c> as fetch does; <see langword="null"/>
    /// when absent. Setting replaces every value; setting <see langword="null"/> removes the header.</summary>
    public string? this[string name]
    {
        get => TryGetValue(name, out var value) ? value : null;
        set
        {
            if (value is null)
            {
                Remove(name);
            }
            else
            {
                Set(name, value);
            }
        }
    }

    /// <summary>Adds a value, keeping any the header already has.</summary>
    public void Add(string name, string value)
    {
        Guard.NotNull(value, nameof(value));
        items.Add(new KeyValuePair<string, string>(Normalize(name), value));
    }

    /// <summary>Replaces every value of the header with <paramref name="value"/>.</summary>
    public void Set(string name, string value)
    {
        Remove(name);
        Add(name, value);
    }

    /// <summary>Removes the header; returns whether it was present.</summary>
    public bool Remove(string name)
    {
        var key = Normalize(name);
        return items.RemoveAll(item => item.Key == key) > 0;
    }

    /// <summary>Whether the header is present.</summary>
    public bool Contains(string name)
    {
        var key = Normalize(name);
        return items.Exists(item => item.Key == key);
    }

    /// <summary>The header's value, several values joined with <c>", "</c>.</summary>
    public bool TryGetValue(string name, out string value)
    {
        var key = Normalize(name);
        string? found = null;
        foreach (var item in items)
        {
            if (item.Key == key)
            {
                found = found is null ? item.Value : found + ", " + item.Value;
            }
        }

        value = found ?? string.Empty;
        return found is not null;
    }

    /// <summary>Each value of the header, in order.</summary>
    public IReadOnlyList<string> GetValues(string name)
    {
        var key = Normalize(name);
        var values = new List<string>();
        foreach (var item in items)
        {
            if (item.Key == key)
            {
                values.Add(item.Value);
            }
        }

        return values;
    }

    /// <inheritdoc/>
    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    // Header names are ASCII tokens; lowering only A-Z keeps globalization tables out of the app.
    internal static string Normalize(string name)
    {
        Guard.NotNull(name, nameof(name));
        if (name.Length == 0)
        {
            throw new ArgumentException("A header name cannot be empty.", nameof(name));
        }

        var upper = -1;
        for (var i = 0; i < name.Length; i++)
        {
            if (name[i] is >= 'A' and <= 'Z')
            {
                upper = i;
                break;
            }
        }

        if (upper < 0)
        {
            return name;
        }

        var chars = name.ToCharArray();
        for (var i = upper; i < chars.Length; i++)
        {
            if (chars[i] is >= 'A' and <= 'Z')
            {
                chars[i] = (char)(chars[i] + 32);
            }
        }

        return new string(chars);
    }
}
