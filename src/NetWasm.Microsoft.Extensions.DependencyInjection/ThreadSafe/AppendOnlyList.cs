// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;

namespace Microsoft.Extensions.DependencyInjection.Generated;

/// <summary>A list one thread at a time appends to while others read it by index.</summary>
internal sealed class AppendOnlyList<T>
{
    private volatile T[] _items = new T[4];
    private volatile int _count;

    internal int Count => _count;

    // A reader takes an index below a count it has read, and the array that holds that item was published before it.
    internal T this[int index] => _items[index];

    internal void Add(T item)
    {
        var count = _count;
        if (count == _items.Length)
        {
            var items = new T[count * 2];
            _items.CopyTo(items, 0);
            _items = items;
        }

        _items[count] = item;
        _count = count + 1;
    }
}
