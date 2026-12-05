// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.ComponentModel;

namespace NetWasm.Browser;

/// <summary>What the browser JSON functions need to read and write a <typeparamref name="T"/>: its schema and the
/// generated column reader and writer. Get one from a generated <see cref="BrowserJsonContext"/>.</summary>
public sealed class BrowserJsonTypeInfo<T>
{
    private readonly Func<BrowserJsonReader, T> read;
    private readonly Action<BrowserJsonWriter, T> write;

    /// <summary>Called by generated code.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public BrowserJsonTypeInfo(string schema, Func<BrowserJsonReader, T> read, Action<BrowserJsonWriter, T> write)
    {
        Schema = schema ?? throw new ArgumentNullException(nameof(schema));
        this.read = read ?? throw new ArgumentNullException(nameof(read));
        this.write = write ?? throw new ArgumentNullException(nameof(write));
    }

    /// <summary>The schema the browser uses to flatten and rebuild values.</summary>
    public string Schema { get; }

    internal T Read(BrowserJsonReader reader) => read(reader);

    internal void Write(BrowserJsonWriter writer, T value) => write(writer, value);
}

/// <summary>Reads values from the columns the browser produced. Used by generated code.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class BrowserJsonReader
{
    private readonly string text;
    private readonly int[] lengths;
    private readonly double[] numbers;
    private readonly int[] shape;
    private int textIndex;
    private int lengthIndex;
    private int numberIndex;
    private int shapeIndex;

    internal BrowserJsonReader(string text, int[] lengths, double[] numbers, int[] shape)
    {
        this.text = text;
        this.lengths = lengths;
        this.numbers = numbers;
        this.shape = shape;
    }

    /// <summary>The next string; <see langword="false"/> when the property was missing. <paramref name="value"/> is
    /// <see langword="null"/> for a JSON <c>null</c>.</summary>
    public bool TryReadString(out string? value)
    {
        var length = lengths[lengthIndex++];
        if (length < 0)
        {
            value = null;
            return length == -1;
        }

        value = text.Substring(textIndex, length);
        textIndex += length;
        return true;
    }

    /// <summary>The next number; <see langword="false"/> when missing or not a number.</summary>
    public bool TryReadNumber(out double value)
    {
        value = numbers[numberIndex++];
        return !double.IsNaN(value);
    }

    /// <summary>The next boolean; <see langword="false"/> when missing.</summary>
    public bool TryReadBoolean(out bool value)
    {
        var number = numbers[numberIndex++];
        value = number != 0;
        return !double.IsNaN(number);
    }

    /// <summary>The next nullable number; <see langword="false"/> when missing.</summary>
    public bool TryReadNullableNumber(out double? value)
    {
        var state = shape[shapeIndex++];
        value = state == 1 ? numbers[numberIndex++] : null;
        return state != -2;
    }

    /// <summary>The next nullable boolean; <see langword="false"/> when missing.</summary>
    public bool TryReadNullableBoolean(out bool? value)
    {
        var state = shape[shapeIndex++];
        value = state == 1 ? numbers[numberIndex++] != 0 : null;
        return state != -2;
    }

    /// <summary>The next array's length; -1 for <c>null</c>, -2 when missing.</summary>
    public int ReadArray() => shape[shapeIndex++];

    /// <summary>Whether the next object is present: 1 present, -1 <c>null</c>, -2 missing.</summary>
    public int ReadObject() => shape[shapeIndex++];
}

/// <summary>Writes values into columns for the browser to build JSON from. Used by generated code.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class BrowserJsonWriter
{
    private string[] parts = new string[16];
    private int[] lengths = new int[16];
    private double[] numbers = new double[16];
    private int[] shape = new int[16];
    private int partCount;
    private int lengthCount;
    private int numberCount;
    private int shapeCount;

    internal BrowserJsonWriter()
    {
    }

    /// <summary>Writes a string, or <c>null</c>.</summary>
    public void WriteString(string? value)
    {
        if (value is null)
        {
            Add(ref lengths, ref lengthCount, -1);
            return;
        }

        Add(ref parts, ref partCount, value);
        Add(ref lengths, ref lengthCount, value.Length);
    }

    /// <summary>Writes a number.</summary>
    public void WriteNumber(double value) => Add(ref numbers, ref numberCount, value);

    /// <summary>Writes a boolean.</summary>
    public void WriteBoolean(bool value) => Add(ref numbers, ref numberCount, value ? 1 : 0);

    /// <summary>Writes a nullable number.</summary>
    public void WriteNullableNumber(double? value)
    {
        Add(ref shape, ref shapeCount, value.HasValue ? 1 : 0);
        if (value.HasValue)
        {
            WriteNumber(value.GetValueOrDefault());
        }
    }

    /// <summary>Writes a nullable boolean.</summary>
    public void WriteNullableBoolean(bool? value)
    {
        Add(ref shape, ref shapeCount, value.HasValue ? 1 : 0);
        if (value.HasValue)
        {
            WriteBoolean(value.GetValueOrDefault());
        }
    }

    /// <summary>Starts an array of <paramref name="length"/> items, or -1 for <c>null</c>.</summary>
    public void WriteArray(int length) => Add(ref shape, ref shapeCount, length);

    /// <summary>Starts an object, or writes <c>null</c> when <paramref name="present"/> is false.</summary>
    public void WriteObject(bool present) => Add(ref shape, ref shapeCount, present ? 1 : -1);

    internal string PackedText() => string.Concat(Trim(parts, partCount));

    internal int[] Lengths() => Trim(lengths, lengthCount);

    internal double[] Numbers() => Trim(numbers, numberCount);

    internal int[] Shape() => Trim(shape, shapeCount);

    private static void Add<TItem>(ref TItem[] items, ref int count, TItem item)
    {
        if (count == items.Length)
        {
            System.Array.Resize(ref items, items.Length * 2);
        }

        items[count++] = item;
    }

    private static TItem[] Trim<TItem>(TItem[] items, int count)
    {
        if (count == items.Length)
        {
            return items;
        }

        var trimmed = new TItem[count];
        System.Array.Copy(items, trimmed, count);
        return trimmed;
    }
}
