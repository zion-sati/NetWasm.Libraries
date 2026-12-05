// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace NetWasm.Browser;

/// <summary>The kind of an <see cref="IndexedDbKey"/>, in IndexedDB's sort order: numbers first, arrays last.</summary>
[SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "IndexedDB's key type names, as System.Text.Json's JsonValueKind uses them.")]
public enum IndexedDbKeyKind
{
    /// <summary>No key: the default <see cref="IndexedDbKey"/>, which no operation accepts.</summary>
    None = 0,

    /// <summary>A number.</summary>
    Number = 1,

    /// <summary>A date, to the millisecond.</summary>
    Date = 2,

    /// <summary>A string, ordered by UTF-16 code unit.</summary>
    String = 3,

    /// <summary>Binary data, ordered byte by byte.</summary>
    Binary = 4,

    /// <summary>An array of keys, ordered element by element.</summary>
    Array = 5,
}

/// <summary>An IndexedDB key: a number, date, string, binary value or array of keys, compared as IndexedDB compares
/// them. Strings, numbers, dates and byte arrays convert implicitly; a <see cref="long"/> converts explicitly, since a
/// key holds integers exactly only up to 2^53.</summary>
/// <remarks>Typed stores keep values as their JSON, where a <see cref="DateTime"/> property is a string. An index over
/// such a property takes string keys (the property's JSON text), not date keys.</remarks>
public readonly struct IndexedDbKey : IEquatable<IndexedDbKey>, IComparable<IndexedDbKey>
{
    private const double MaxSafeInteger = 9007199254740991;
    private readonly double number;
    private readonly object? reference;

    private IndexedDbKey(IndexedDbKeyKind kind, double number, object? reference)
    {
        Kind = kind;
        this.number = number;
        this.reference = reference;
    }

    /// <summary>The kind of key; <see cref="IndexedDbKeyKind.None"/> for the default value.</summary>
    public IndexedDbKeyKind Kind { get; }

    /// <summary>A number key. NaN is not a valid key.</summary>
    public static IndexedDbKey FromNumber(double value)
    {
        if (double.IsNaN(value))
        {
            throw new ArgumentException("NaN is not a valid IndexedDB key.", nameof(value));
        }

        return new IndexedDbKey(IndexedDbKeyKind.Number, value, null);
    }

    /// <summary>A date key, to the millisecond.</summary>
    public static IndexedDbKey FromDate(DateTimeOffset value) =>
        new(IndexedDbKeyKind.Date, value.ToUnixTimeMilliseconds(), null);

    /// <summary>A date key, to the millisecond. A <see cref="DateTimeKind.Unspecified"/> value is taken as UTC.</summary>
    public static IndexedDbKey FromDate(DateTime value) =>
        FromDate(value.Kind == DateTimeKind.Unspecified
            ? new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc))
            : new DateTimeOffset(value));

    /// <summary>A string key.</summary>
    public static IndexedDbKey FromString(string value)
    {
        Guard.NotNull(value, nameof(value));
        return new IndexedDbKey(IndexedDbKeyKind.String, 0, value);
    }

    /// <summary>A binary key holding a copy of <paramref name="value"/>.</summary>
    public static IndexedDbKey FromBinary(ReadOnlySpan<byte> value) =>
        new(IndexedDbKeyKind.Binary, 0, value.ToArray());

    /// <summary>An array key holding <paramref name="items"/>.</summary>
    public static IndexedDbKey Array(params IndexedDbKey[] items)
    {
        Guard.NotNull(items, nameof(items));
        var copy = new IndexedDbKey[items.Length];
        for (var i = 0; i < items.Length; i++)
        {
            copy[i] = items[i].Require();
        }

        return new IndexedDbKey(IndexedDbKeyKind.Array, 0, copy);
    }

    /// <summary>A string key.</summary>
    public static implicit operator IndexedDbKey(string value) => FromString(value);

    /// <summary>A number key.</summary>
    public static implicit operator IndexedDbKey(int value) => FromNumber(value);

    /// <summary>A number key.</summary>
    public static implicit operator IndexedDbKey(double value) => FromNumber(value);

    /// <summary>A date key.</summary>
    public static implicit operator IndexedDbKey(DateTime value) => FromDate(value);

    /// <summary>A date key.</summary>
    public static implicit operator IndexedDbKey(DateTimeOffset value) => FromDate(value);

    /// <summary>A binary key holding a copy of <paramref name="value"/>.</summary>
    public static implicit operator IndexedDbKey(byte[] value)
    {
        Guard.NotNull(value, nameof(value));
        return FromBinary(value);
    }

    /// <summary>A number key. Throws <see cref="ArgumentOutOfRangeException"/> beyond ±2^53, where a key would lose
    /// precision.</summary>
    public static explicit operator IndexedDbKey(long value)
    {
        if (value > MaxSafeInteger || value < -MaxSafeInteger)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "An IndexedDB key holds integers exactly only up to 2^53.");
        }

        return FromNumber(value);
    }

    /// <summary>The number of a <see cref="IndexedDbKeyKind.Number"/> key.</summary>
    public double AsNumber() => Expect(IndexedDbKeyKind.Number).number;

    /// <summary>The date of a <see cref="IndexedDbKeyKind.Date"/> key, in UTC.</summary>
    public DateTimeOffset AsDate() => DateTimeOffset.FromUnixTimeMilliseconds((long)Expect(IndexedDbKeyKind.Date).number);

    /// <summary>The string of a <see cref="IndexedDbKeyKind.String"/> key.</summary>
    public string AsString() => (string)Expect(IndexedDbKeyKind.String).reference!;

    /// <summary>A copy of the bytes of a <see cref="IndexedDbKeyKind.Binary"/> key.</summary>
    public byte[] AsBinary() => (byte[])((byte[])Expect(IndexedDbKeyKind.Binary).reference!).Clone();

    /// <summary>The items of an <see cref="IndexedDbKeyKind.Array"/> key.</summary>
    public IReadOnlyList<IndexedDbKey> AsArray() => (IndexedDbKey[])Expect(IndexedDbKeyKind.Array).reference!;

    /// <summary>Compares as IndexedDB does: by kind (number, date, string, binary, array), then by value.</summary>
    public int CompareTo(IndexedDbKey other)
    {
        Require();
        other.Require();
        if (Kind != other.Kind)
        {
            return Kind < other.Kind ? -1 : 1;
        }

        switch (Kind)
        {
            case IndexedDbKeyKind.Number:
            case IndexedDbKeyKind.Date:
                return number < other.number ? -1 : number > other.number ? 1 : 0;
            case IndexedDbKeyKind.String:
                return Math.Sign(string.CompareOrdinal((string)reference!, (string)other.reference!));
            case IndexedDbKeyKind.Binary:
                return CompareBytes((byte[])reference!, (byte[])other.reference!);
            default:
                var a = (IndexedDbKey[])reference!;
                var b = (IndexedDbKey[])other.reference!;
                for (var i = 0; i < a.Length && i < b.Length; i++)
                {
                    var c = a[i].CompareTo(b[i]);
                    if (c != 0)
                    {
                        return c;
                    }
                }

                return a.Length.CompareTo(b.Length);
        }
    }

    /// <inheritdoc/>
    public bool Equals(IndexedDbKey other) =>
        Kind == other.Kind && (Kind == IndexedDbKeyKind.None || CompareTo(other) == 0);

    /// <inheritdoc/>
    [SuppressMessage("Naming", "CA1725:Parameter names should match base declaration", Justification = "The two target frameworks name ValueType.Equals' parameter differently (obj, value).")]
    public override bool Equals(object? obj) => obj is IndexedDbKey other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        switch (Kind)
        {
            case IndexedDbKeyKind.Number:
            case IndexedDbKeyKind.Date:
                return HashCode.Combine(Kind, number == 0 ? 0d : number);
            case IndexedDbKeyKind.String:
                return HashCode.Combine(Kind, StringComparer.Ordinal.GetHashCode((string)reference!));
            case IndexedDbKeyKind.Binary:
            {
                var hash = new HashCode();
                hash.Add(Kind);
                foreach (var b in (byte[])reference!)
                {
                    hash.Add(b);
                }

                return hash.ToHashCode();
            }

            case IndexedDbKeyKind.Array:
            {
                var hash = new HashCode();
                hash.Add(Kind);
                foreach (var item in (IndexedDbKey[])reference!)
                {
                    hash.Add(item);
                }

                return hash.ToHashCode();
            }

            default:
                return 0;
        }
    }

    /// <inheritdoc/>
    public override string ToString() => Kind switch
    {
        IndexedDbKeyKind.Number => number.ToString(CultureInfo.InvariantCulture),
        IndexedDbKeyKind.Date => AsDate().ToString("O", CultureInfo.InvariantCulture),
        IndexedDbKeyKind.String => (string)reference!,
        IndexedDbKeyKind.Binary => Convert.ToBase64String((byte[])reference!),
        IndexedDbKeyKind.Array => "[" + string.Join(", ", (IndexedDbKey[])reference!) + "]",
        _ => "(no key)",
    };

    /// <summary>Whether two keys are equal as IndexedDB compares them.</summary>
    public static bool operator ==(IndexedDbKey left, IndexedDbKey right) => left.Equals(right);

    /// <summary>Whether two keys differ as IndexedDB compares them.</summary>
    public static bool operator !=(IndexedDbKey left, IndexedDbKey right) => !left.Equals(right);

    /// <summary>Whether <paramref name="left"/> sorts before <paramref name="right"/>.</summary>
    public static bool operator <(IndexedDbKey left, IndexedDbKey right) => left.CompareTo(right) < 0;

    /// <summary>Whether <paramref name="left"/> sorts after <paramref name="right"/>.</summary>
    public static bool operator >(IndexedDbKey left, IndexedDbKey right) => left.CompareTo(right) > 0;

    /// <summary>Whether <paramref name="left"/> sorts before or with <paramref name="right"/>.</summary>
    public static bool operator <=(IndexedDbKey left, IndexedDbKey right) => left.CompareTo(right) <= 0;

    /// <summary>Whether <paramref name="left"/> sorts after or with <paramref name="right"/>.</summary>
    public static bool operator >=(IndexedDbKey left, IndexedDbKey right) => left.CompareTo(right) >= 0;

    /// <summary>This key; throws <see cref="ArgumentException"/> for the default value, which is no key.</summary>
    internal IndexedDbKey Require()
    {
        if (Kind == IndexedDbKeyKind.None)
        {
            throw new ArgumentException("The default IndexedDbKey is no key; give a number, date, string, binary value or array.");
        }

        return this;
    }

    // The form keys cross to JavaScript in (build/js/indexeddb.mjs reads and writes the same): one string and a
    // number column, so neither side formats or parses numbers. 'n' a number and 'd' a date (milliseconds) take the
    // next number; 's' a string and 'b' binary (one char per byte) take their length from it, then their chars;
    // 'a' an array takes its count from it, then its items.
    internal string Encode(List<double> numbers)
    {
        switch (Require().Kind)
        {
            case IndexedDbKeyKind.Number:
                numbers.Add(number);
                return "n";
            case IndexedDbKeyKind.Date:
                numbers.Add(number);
                return "d";
            case IndexedDbKeyKind.String:
                var s = (string)reference!;
                numbers.Add(s.Length);
                return "s" + s;
            case IndexedDbKeyKind.Binary:
                var bytes = (byte[])reference!;
                var chars = new char[bytes.Length];
                for (var i = 0; i < bytes.Length; i++)
                {
                    chars[i] = (char)bytes[i];
                }

                numbers.Add(bytes.Length);
                return "b" + new string(chars);
            default:
                var items = (IndexedDbKey[])reference!;
                numbers.Add(items.Length);
                var parts = new string[items.Length + 1];
                parts[0] = "a";
                for (var i = 0; i < items.Length; i++)
                {
                    parts[i + 1] = items[i].Encode(numbers);
                }

                return string.Concat(parts);
        }
    }

    internal static IndexedDbKey Decode(string text, double[] numbers, ref int position, ref int numberIndex)
    {
        var kind = text[position++];
        switch (kind)
        {
            case 'n':
                return FromNumber(numbers[numberIndex++]);
            case 'd':
                return new IndexedDbKey(IndexedDbKeyKind.Date, numbers[numberIndex++], null);
            case 's':
            {
                var length = (int)numbers[numberIndex++];
                var value = text.Substring(position, length);
                position += length;
                return new IndexedDbKey(IndexedDbKeyKind.String, 0, value);
            }

            case 'b':
            {
                var length = (int)numbers[numberIndex++];
                var bytes = new byte[length];
                for (var i = 0; i < length; i++)
                {
                    bytes[i] = (byte)text[position + i];
                }

                position += length;
                return new IndexedDbKey(IndexedDbKeyKind.Binary, 0, bytes);
            }

            case 'a':
            {
                var count = (int)numbers[numberIndex++];
                var items = new IndexedDbKey[count];
                for (var i = 0; i < count; i++)
                {
                    items[i] = Decode(text, numbers, ref position, ref numberIndex);
                }

                return new IndexedDbKey(IndexedDbKeyKind.Array, 0, items);
            }

            default:
                throw new FormatException("Unknown IndexedDB key form '" + kind + "'.");
        }
    }

    private IndexedDbKey Expect(IndexedDbKeyKind kind)
    {
        if (Kind != kind)
        {
            throw new InvalidOperationException("The key is " + Kind + ", not " + kind + ".");
        }

        return this;
    }

    private static int CompareBytes(byte[] a, byte[] b)
    {
        for (var i = 0; i < a.Length && i < b.Length; i++)
        {
            if (a[i] != b[i])
            {
                return a[i] < b[i] ? -1 : 1;
            }
        }

        return a.Length.CompareTo(b.Length);
    }
}
