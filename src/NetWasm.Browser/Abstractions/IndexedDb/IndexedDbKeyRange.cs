// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;

namespace NetWasm.Browser;

/// <summary>A range of IndexedDB keys, for queries, counts, deletes and cursors.</summary>
public sealed class IndexedDbKeyRange
{
    private IndexedDbKeyRange(IndexedDbKey? lower, IndexedDbKey? upper, bool excludeLower, bool excludeUpper)
    {
        Lower = lower;
        Upper = upper;
        ExcludeLower = excludeLower;
        ExcludeUpper = excludeUpper;
    }

    /// <summary>The lower bound; <see langword="null"/> for none.</summary>
    public IndexedDbKey? Lower { get; }

    /// <summary>The upper bound; <see langword="null"/> for none.</summary>
    public IndexedDbKey? Upper { get; }

    /// <summary>Whether the lower bound itself is outside the range.</summary>
    public bool ExcludeLower { get; }

    /// <summary>Whether the upper bound itself is outside the range.</summary>
    public bool ExcludeUpper { get; }

    /// <summary>Exactly <paramref name="key"/>.</summary>
    public static IndexedDbKeyRange Exactly(IndexedDbKey key)
    {
        key.Require();
        return new IndexedDbKeyRange(key, key, false, false);
    }

    /// <summary>The keys from <paramref name="lower"/> to <paramref name="upper"/>, each bound included unless
    /// excluded. Throws <see cref="ArgumentException"/> when the range would be empty.</summary>
    public static IndexedDbKeyRange Between(IndexedDbKey lower, IndexedDbKey upper, bool excludeLower = false, bool excludeUpper = false)
    {
        var order = lower.Require().CompareTo(upper.Require());
        if (order > 0 || (order == 0 && (excludeLower || excludeUpper)))
        {
            throw new ArgumentException("The range is empty: its lower bound is above its upper bound.", nameof(upper));
        }

        return new IndexedDbKeyRange(lower, upper, excludeLower, excludeUpper);
    }

    /// <summary>The keys from <paramref name="lower"/> up.</summary>
    public static IndexedDbKeyRange From(IndexedDbKey lower, bool exclusive = false)
    {
        lower.Require();
        return new IndexedDbKeyRange(lower, null, exclusive, false);
    }

    /// <summary>The keys up to <paramref name="upper"/>.</summary>
    public static IndexedDbKeyRange UpTo(IndexedDbKey upper, bool exclusive = false)
    {
        upper.Require();
        return new IndexedDbKeyRange(null, upper, false, exclusive);
    }

    /// <summary>The string keys starting with <paramref name="prefix"/>.</summary>
    public static IndexedDbKeyRange StartsWith(string prefix)
    {
        Guard.NotNull(prefix, nameof(prefix));
        return new IndexedDbKeyRange(prefix, prefix + "￿", false, false);
    }

    /// <summary>Whether <paramref name="key"/> is in the range.</summary>
    public bool Includes(IndexedDbKey key)
    {
        key.Require();
        if (Lower is IndexedDbKey lower)
        {
            var c = key.CompareTo(lower);
            if (c < 0 || (c == 0 && ExcludeLower))
            {
                return false;
            }
        }

        if (Upper is IndexedDbKey upper)
        {
            var c = key.CompareTo(upper);
            if (c > 0 || (c == 0 && ExcludeUpper))
            {
                return false;
            }
        }

        return true;
    }

    // Crosses to JavaScript as flags (lower present, excluded, upper present, excluded) and the bounds; see
    // IndexedDbKey.Encode.
    internal string Encode(List<double> numbers) =>
        (Lower is null ? "0" : "1") + (ExcludeLower ? "1" : "0") + (Upper is null ? "0" : "1") + (ExcludeUpper ? "1" : "0") +
        (Lower is IndexedDbKey lower ? lower.Encode(numbers) : "") + (Upper is IndexedDbKey upper ? upper.Encode(numbers) : "");
}
