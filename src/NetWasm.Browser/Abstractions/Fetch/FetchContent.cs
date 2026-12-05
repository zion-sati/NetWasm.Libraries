// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace NetWasm.Browser;

/// <summary>The body of a request. Create one with <see cref="Text"/>, <see cref="Bytes(byte[], string)"/>,
/// <see cref="Form"/> or <see cref="Json{T}(T, JsonTypeInfo{T})"/>.</summary>
public abstract class FetchContent
{
    private protected FetchContent(string contentType)
    {
        ContentType = contentType;
    }

    /// <summary>The <c>Content-Type</c> sent with the body.</summary>
    public string ContentType { get; }

    // Text bodies cross to JavaScript as strings, which encodes them; byte bodies cross as bytes.
    internal abstract bool IsText { get; }

    /// <summary>A text body, sent as UTF-8.</summary>
    public static FetchContent Text(string text, string contentType = "text/plain;charset=UTF-8")
    {
        Guard.NotNull(text, nameof(text));
        return new TextContent(text, contentType);
    }

    /// <summary>A binary body.</summary>
    public static FetchContent Bytes(byte[] bytes, string contentType = "application/octet-stream")
    {
        Guard.NotNull(bytes, nameof(bytes));
        return new BytesContent(bytes, contentType);
    }

    /// <summary>A binary body, copied.</summary>
    public static FetchContent Bytes(ReadOnlySpan<byte> bytes, string contentType = "application/octet-stream") =>
        new BytesContent(bytes.ToArray(), contentType);

    /// <summary>A JSON body that is already serialized.</summary>
    public static FetchContent Json(string json) => Text(json, "application/json");

    /// <summary>A JSON body, serialized with System.Text.Json source-generated metadata.</summary>
    public static FetchContent Json<T>(T value, JsonTypeInfo<T> typeInfo)
    {
        Guard.NotNull(typeInfo, nameof(typeInfo));
        return new BytesContent(JsonSerializer.SerializeToUtf8Bytes(value, typeInfo), "application/json");
    }

    /// <summary>A JSON body, written with a generated <see cref="BrowserJsonContext"/>'s metadata.</summary>
    public static FetchContent Json<T>(T value, BrowserJsonTypeInfo<T> typeInfo) => Json(BrowserJson.Stringify(value, typeInfo));

    /// <summary>An HTML form body (<c>application/x-www-form-urlencoded</c>).</summary>
    public static FetchContent Form(IEnumerable<KeyValuePair<string, string>> fields)
    {
        Guard.NotNull(fields, nameof(fields));
        var text = new StringBuilder();
        foreach (var field in fields)
        {
            if (text.Length > 0)
            {
                text.Append('&');
            }

            text.Append(Uri.EscapeDataString(field.Key)).Append('=').Append(Uri.EscapeDataString(field.Value));
        }

        return new TextContent(text.ToString().Replace("%20", "+"), "application/x-www-form-urlencoded");
    }

    /// <summary>The body as bytes, as sent.</summary>
    public abstract byte[] ToByteArray();

    /// <summary>The body as text, decoding bytes as UTF-8.</summary>
    public abstract string ToText();

    private sealed class TextContent : FetchContent
    {
        private readonly string text;

        public TextContent(string text, string contentType)
            : base(contentType)
        {
            this.text = text;
        }

        internal override bool IsText => true;

        public override byte[] ToByteArray() => Encoding.UTF8.GetBytes(text);

        public override string ToText() => text;
    }

    private sealed class BytesContent : FetchContent
    {
        private readonly byte[] bytes;

        public BytesContent(byte[] bytes, string contentType)
            : base(contentType)
        {
            this.bytes = bytes;
        }

        internal override bool IsText => false;

        public override byte[] ToByteArray() => bytes;

        public override string ToText() => Encoding.UTF8.GetString(bytes);
    }
}
