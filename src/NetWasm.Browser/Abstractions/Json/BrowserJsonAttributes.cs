// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;

namespace NetWasm.Browser;

/// <summary>Base class of a browser JSON context: a <see langword="partial"/> class marked with
/// <see cref="BrowserJsonSerializableAttribute"/> for each type it handles. The source generator in the package adds the base class, a static
/// <c>Default</c> instance with one <see cref="BrowserJsonTypeInfo{T}"/> property per type.</summary>
/// <remarks>The browser parses and writes the JSON; only the values cross to C#. Compared with System.Text.Json this
/// adds a few kilobytes to the app instead of over a hundred, and parses large payloads faster.</remarks>
public abstract class BrowserJsonContext
{
}

/// <summary>Asks the source generator for a <see cref="BrowserJsonTypeInfo{T}"/> for <see cref="Type"/> on a
/// <see cref="BrowserJsonContext"/>.</summary>
/// <remarks>Supported: <see cref="string"/>, <see cref="bool"/>, numbers (as JSON numbers; 64-bit integers beyond
/// 2^53 lose precision), enums (as numbers), their nullable forms, arrays and lists, and classes or structs with a
/// public parameterless or positional constructor and public properties. <c>[JsonPropertyName]</c> and
/// <c>[JsonIgnore]</c> are honoured.</remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class BrowserJsonSerializableAttribute : Attribute
{
    /// <summary>Requests a type info for <paramref name="type"/>.</summary>
    public BrowserJsonSerializableAttribute(Type type)
    {
        Type = type;
    }

    /// <summary>The type to handle.</summary>
    public Type Type { get; }

    /// <summary>The name of the generated property; by default the type name (<c>NoteArray</c> for <c>Note[]</c>,
    /// <c>ListNote</c> for <c>List&lt;Note&gt;</c>).</summary>
    public string? TypeInfoPropertyName { get; set; }
}

/// <summary>How JSON property names are derived from C# property names.</summary>
public enum BrowserJsonNaming
{
    /// <summary>The C# name, unchanged (System.Text.Json's default).</summary>
    AsIs = 0,

    /// <summary>camelCase, as most web APIs use.</summary>
    CamelCase = 1,
}

/// <summary>Options for a <see cref="BrowserJsonContext"/>.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class BrowserJsonOptionsAttribute : Attribute
{
    /// <summary>How JSON property names are derived; <c>[JsonPropertyName]</c> still wins.</summary>
    public BrowserJsonNaming PropertyNaming { get; set; }
}
