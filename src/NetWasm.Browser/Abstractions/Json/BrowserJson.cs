// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Threading;
using System.Threading.Tasks;

namespace NetWasm.Browser;

/// <summary>JSON for types from a generated <see cref="BrowserJsonContext"/>. In a NetWasm app the browser parses and
/// writes the JSON (<c>JSON.parse</c>, <c>JSON.stringify</c>) and only the values cross to C#; on ordinary .NET (unit
/// tests) System.Text.Json does, with the same results.</summary>
/// <remarks>The fetch and storage members take a <see cref="BrowserJsonTypeInfo{T}"/> as readily as a
/// <c>JsonTypeInfo&lt;T&gt;</c>: <c>fetch.GetFromJsonAsync(url, AppJson.Default.Note)</c>.</remarks>
public static partial class BrowserJson
{
    /// <summary>Parses <paramref name="json"/>. Invalid JSON throws <see cref="BrowserException"/> with
    /// <see cref="BrowserError.Syntax"/>. Properties the JSON lacks keep their defaults; properties the type lacks are
    /// ignored.</summary>
    public static T Parse<T>(string json, BrowserJsonTypeInfo<T> typeInfo)
    {
        Guard.NotNull(json, nameof(json));
        Guard.NotNull(typeInfo, nameof(typeInfo));
        return typeInfo.Read(ParseColumns(json, typeInfo.Schema));
    }

    /// <summary>Writes <paramref name="value"/> as JSON.</summary>
    public static string Stringify<T>(T value, BrowserJsonTypeInfo<T> typeInfo)
    {
        Guard.NotNull(typeInfo, nameof(typeInfo));
        var writer = new BrowserJsonWriter();
        typeInfo.Write(writer, value);
        return StringifyColumns(typeInfo.Schema, writer);
    }

    internal static async Task<T> ReadResponseAsync<T>(FetchResponse response, BrowserJsonTypeInfo<T> typeInfo,
        CancellationToken cancellationToken)
    {
        Guard.NotNull(typeInfo, nameof(typeInfo));
        var columns = ParseResponseColumnsAsync(response, typeInfo.Schema, cancellationToken);
        if (columns is not null)
        {
            return typeInfo.Read(await columns.ConfigureAwait(false));
        }

        return Parse(await response.ReadAsStringAsync(cancellationToken).ConfigureAwait(false), typeInfo);
    }

    private static partial BrowserJsonReader ParseColumns(string json, string schema);

    private static partial string StringifyColumns(string schema, BrowserJsonWriter writer);

    /// <summary>Parses a response body where it is, or returns <see langword="null"/> to read it as text.</summary>
    private static partial Task<BrowserJsonReader>? ParseResponseColumnsAsync(FetchResponse response, string schema,
        CancellationToken cancellationToken);
}
