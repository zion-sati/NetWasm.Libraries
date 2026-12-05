// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace NetWasm.Browser;

// BrowserJson on ordinary .NET (unit tests): System.Text.Json's reader stands in for JSON.parse, and the output is
// written as JSON.stringify writes it. The browser is the reference: values are coerced as build/js/json.mjs coerces
// them (String(), Number(), truthiness), map keys follow JavaScript's property order, and numbers and strings are
// formatted as JSON.stringify formats them, so generated code gives the same results in tests as in the browser.
public static partial class BrowserJson
{
    private static readonly Dictionary<string, Node> Compiled = new(StringComparer.Ordinal);

    private static partial BrowserJsonReader ParseColumns(string json, string schema)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4096 });
        }
        catch (JsonException e)
        {
            throw new BrowserException(BrowserError.Syntax, e.Message);
        }

        using (document)
        {
            var columns = new Columns();
            Flatten(document.RootElement, present: true, Compile(schema), columns);
            return new BrowserJsonReader(columns.Text.ToString(), columns.Lengths.ToArray(), columns.Numbers.ToArray(), columns.Shape.ToArray());
        }
    }

    private static partial string StringifyColumns(string schema, BrowserJsonWriter writer)
    {
        var cursor = new Cursor(writer.PackedText(), writer.Lengths(), writer.Numbers(), writer.Shape());
        var json = new StringBuilder();
        Build(Compile(schema), cursor, json);
        return json.ToString();
    }

    private static partial Task<BrowserJsonReader>? ParseResponseColumnsAsync(FetchResponse response, string schema,
        CancellationToken cancellationToken) => null;

    private static Node Compile(string schema)
    {
        lock (Compiled)
        {
            if (Compiled.TryGetValue(schema, out var cached))
            {
                return cached;
            }

            var index = 0;
            var node = Type(schema, ref index);
            Compiled[schema] = node;
            return node;
        }
    }

    private static Node Type(string schema, ref int i)
    {
        var c = schema[i++];
        switch (c)
        {
            case 's':
                return new Node('s');
            case 'n' or 'b':
                if (i < schema.Length && schema[i] == '?')
                {
                    i++;
                    return new Node(char.ToUpperInvariant(c));
                }

                return new Node(c);
            case '[' or '<':
            {
                var of = Type(schema, ref i);
                i++;
                return new Node(c == '[' ? 'a' : 'm') { Of = of };
            }

            case '{':
            {
                var fields = new List<KeyValuePair<string, Node>>();
                while (schema[i] != '}')
                {
                    var colon = schema.IndexOf(':', i);
                    var name = Uri.UnescapeDataString(schema.Substring(i, colon - i));
                    i = colon + 1;
                    fields.Add(new KeyValuePair<string, Node>(name, Type(schema, ref i)));
                    if (schema[i] == ',')
                    {
                        i++;
                    }
                }

                i++;
                return new Node('o') { Fields = fields };
            }

            default:
                throw new FormatException("Bad browser JSON schema at " + (i - 1).ToString(CultureInfo.InvariantCulture) + ".");
        }
    }

    // ---- JavaScript semantics ----

    // ToBoolean: what `value ? 1 : 0` gives for a parsed JSON value.
    private static bool Truthy(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True or JsonValueKind.Object or JsonValueKind.Array => true,
        JsonValueKind.Number => value.GetDouble() is var d && d != 0 && !double.IsNaN(d),
        JsonValueKind.String => value.GetString()!.Length > 0,
        _ => false,
    };

    // Number(value) for a parsed JSON value.
    private static double JsNumber(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number => value.GetDouble(),
        JsonValueKind.True => 1,
        JsonValueKind.False or JsonValueKind.Null => 0,
        JsonValueKind.String => StringToNumber(value.GetString()!),
        JsonValueKind.Array => StringToNumber(JsString(value)),
        _ => double.NaN,
    };

    // ToNumber for a string: trimmed; empty is 0; 0x/0o/0b prefixes; Infinity; otherwise a decimal literal.
    private static double StringToNumber(string text)
    {
        var s = text.Trim(' ', '\t', '\n', '\v', '\f', '\r', '\u00A0', '\u1680', '\u2028', '\u2029', '\u202F', '\u205F', '\u3000', '\uFEFF',
            '\u2000', '\u2001', '\u2002', '\u2003', '\u2004', '\u2005', '\u2006', '\u2007', '\u2008', '\u2009', '\u200A');
        if (s.Length == 0)
        {
            return 0;
        }

        if (s.Length > 2 && s[0] == '0' && (s[1] | 0x20) is 'x' or 'o' or 'b')
        {
            var radix = (s[1] | 0x20) switch { 'x' => 16, 'o' => 8, _ => 2 };
            double result = 0;
            for (var i = 2; i < s.Length; i++)
            {
                var digit = char.IsDigit(s[i]) ? s[i] - '0' : (s[i] | 0x20) is >= 'a' and <= 'f' ? (s[i] | 0x20) - 'a' + 10 : 99;
                if (digit >= radix)
                {
                    return double.NaN;
                }

                result = (result * radix) + digit;
            }

            return result;
        }

        switch (s)
        {
            case "Infinity" or "+Infinity": return double.PositiveInfinity;
            case "-Infinity": return double.NegativeInfinity;
        }

        foreach (var ch in s)
        {
            if (!(char.IsDigit(ch) || ch is '+' or '-' or '.' or 'e' or 'E'))
            {
                return double.NaN;
            }
        }

        return double.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out var parsed) ? parsed : double.NaN;
    }

    // String(value) for a parsed JSON value.
    private static string JsString(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Number => NumberToString(value.GetDouble()),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => "null",
        JsonValueKind.Array => string.Join(",", value.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.Null ? "" : JsString(e))),
        _ => "[object Object]",
    };

    // Number::toString: the shortest digits that round-trip, laid out as ECMAScript lays them out.
    internal static string NumberToString(double value)
    {
        if (double.IsNaN(value))
        {
            return "NaN";
        }

        if (double.IsInfinity(value))
        {
            return value > 0 ? "Infinity" : "-Infinity";
        }

        if (value == 0)
        {
            return "0";
        }

        var round = Math.Abs(value).ToString("R", CultureInfo.InvariantCulture);
        var e = round.IndexOf('E', StringComparison.Ordinal);
        var mantissa = e < 0 ? round : round.Substring(0, e);
        var exponent = e < 0 ? 0 : int.Parse(round.AsSpan(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var point = mantissa.IndexOf('.');
        var digits = point < 0 ? mantissa : mantissa.Remove(point, 1);
        var n = (point < 0 ? mantissa.Length : point) + exponent;
        var lead = 0;
        while (lead < digits.Length - 1 && digits[lead] == '0')
        {
            lead++;
            n--;
        }

        digits = digits.Substring(lead).TrimEnd('0');
        if (digits.Length == 0)
        {
            digits = "0";
        }

        var k = digits.Length;
        string text;
        if (k <= n && n <= 21)
        {
            text = digits + new string('0', n - k);
        }
        else if (0 < n && n <= 21)
        {
            text = digits.Substring(0, n) + "." + digits.Substring(n);
        }
        else if (-6 < n && n <= 0)
        {
            text = "0." + new string('0', -n) + digits;
        }
        else
        {
            var sign = n - 1 < 0 ? "-" : "+";
            var power = Math.Abs(n - 1).ToString(CultureInfo.InvariantCulture);
            text = (k == 1 ? digits : digits.Substring(0, 1) + "." + digits.Substring(1)) + "e" + sign + power;
        }

        return value < 0 ? "-" + text : text;
    }

    // An array index ("0" to "4294967294" with no leading zeros): such keys come first in a JavaScript object.
    private static bool IsArrayIndex(string key, out uint index)
    {
        index = 0;
        if (key.Length == 0 || key.Length > 10 || (key.Length > 1 && key[0] == '0'))
        {
            return false;
        }

        ulong value = 0;
        foreach (var ch in key)
        {
            if (ch is < '0' or > '9')
            {
                return false;
            }

            value = (value * 10) + (ulong)(ch - '0');
        }

        if (value > 4294967294)
        {
            return false;
        }

        index = (uint)value;
        return true;
    }

    // A JavaScript object's own keys with their values: one entry per key (the last value wins, at the first key's
    // place), array indexes first in ascending order, then the other keys in insertion order.
    private static List<KeyValuePair<string, T>> JsObjectOrder<T>(IEnumerable<KeyValuePair<string, T>> entries)
    {
        var order = new List<string>();
        var values = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (!values.ContainsKey(entry.Key))
            {
                order.Add(entry.Key);
            }

            values[entry.Key] = entry.Value;
        }

        var indexes = order.Where(k => IsArrayIndex(k, out _)).OrderBy(k => { IsArrayIndex(k, out var i); return i; });
        return indexes.Concat(order.Where(k => !IsArrayIndex(k, out _))).Select(k => new KeyValuePair<string, T>(k, values[k])).ToList();
    }

    // JSON.stringify's quoting: only '"', '\\', control characters and lone surrogates are escaped.
    private static void Quote(StringBuilder json, string s)
    {
        json.Append('"');
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            switch (ch)
            {
                case '"': json.Append("\\\""); break;
                case '\\': json.Append("\\\\"); break;
                case '\b': json.Append("\\b"); break;
                case '\f': json.Append("\\f"); break;
                case '\n': json.Append("\\n"); break;
                case '\r': json.Append("\\r"); break;
                case '\t': json.Append("\\t"); break;
                default:
                    var lone = char.IsHighSurrogate(ch) ? !(i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) :
                        char.IsLowSurrogate(ch) && !(i > 0 && char.IsHighSurrogate(s[i - 1]));
                    if (ch < ' ' || lone)
                    {
                        json.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        json.Append(ch);
                    }

                    break;
            }
        }

        json.Append('"');
    }

    // ---- parse: a parsed value into columns, as json.mjs flatten() ----

    private static void AddString(Columns c, string s)
    {
        c.Text.Append(s);
        c.Lengths.Add(s.Length);
    }

    private static void Flatten(JsonElement value, bool present, Node node, Columns c)
    {
        var isNull = !present || value.ValueKind == JsonValueKind.Null;
        switch (node.Kind)
        {
            case 's':
                if (!present) c.Lengths.Add(-2);
                else if (isNull) c.Lengths.Add(-1);
                else AddString(c, JsString(value));
                return;
            case 'n':
                c.Numbers.Add(present && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : double.NaN);
                return;
            case 'b':
                c.Numbers.Add(isNull ? double.NaN : Truthy(value) ? 1 : 0);
                return;
            case 'N' or 'B':
                if (!present) c.Shape.Add(-2);
                else if (isNull) c.Shape.Add(0);
                else
                {
                    c.Shape.Add(1);
                    c.Numbers.Add(node.Kind == 'N' ? JsNumber(value) : Truthy(value) ? 1 : 0);
                }

                return;
            case 'a':
                if (!present) c.Shape.Add(-2);
                else if (value.ValueKind != JsonValueKind.Array) c.Shape.Add(-1);
                else
                {
                    c.Shape.Add(value.GetArrayLength());
                    foreach (var item in value.EnumerateArray()) Flatten(item, present: true, node.Of!, c);
                }

                return;
            case 'm':
                if (!present) c.Shape.Add(-2);
                else if (value.ValueKind != JsonValueKind.Object) c.Shape.Add(-1);
                else
                {
                    var entries = JsObjectOrder(value.EnumerateObject().Select(p => new KeyValuePair<string, JsonElement>(p.Name, p.Value)));
                    c.Shape.Add(entries.Count);
                    foreach (var entry in entries)
                    {
                        AddString(c, entry.Key);
                        Flatten(entry.Value, present: true, node.Of!, c);
                    }
                }

                return;
            default:
                if (!present) c.Shape.Add(-2);
                else if (value.ValueKind != JsonValueKind.Object) c.Shape.Add(-1);
                else
                {
                    c.Shape.Add(1);
                    foreach (var field in node.Fields!)
                    {
                        // JSON.parse keeps the last of duplicate keys; so does TryGetProperty.
                        var has = value.TryGetProperty(field.Key, out var fieldValue);
                        Flatten(fieldValue, has, field.Value, c);
                    }
                }

                return;
        }
    }

    // ---- stringify: columns back into a value, written as JSON.stringify writes it ----

    private static string? TakeString(Cursor c)
    {
        var length = c.Lengths[c.L++];
        if (length < 0)
        {
            return null;
        }

        var s = c.Text.Substring(c.P, length);
        c.P += length;
        return s;
    }

    private static void WriteNumber(StringBuilder json, double value) =>
        json.Append(double.IsNaN(value) || double.IsInfinity(value) ? "null" : NumberToString(value));

    private static void Build(Node node, Cursor c, StringBuilder json)
    {
        switch (node.Kind)
        {
            case 's':
            {
                var s = TakeString(c);
                if (s is null) json.Append("null");
                else Quote(json, s);
                return;
            }

            case 'n':
                WriteNumber(json, c.Numbers[c.N++]);
                return;
            case 'b':
                json.Append(c.Numbers[c.N++] != 0 ? "true" : "false");
                return;
            case 'N' or 'B':
                if (c.Shape[c.S++] != 1) json.Append("null");
                else if (node.Kind == 'N') WriteNumber(json, c.Numbers[c.N++]);
                else json.Append(c.Numbers[c.N++] != 0 ? "true" : "false");
                return;
            case 'a':
            {
                var length = c.Shape[c.S++];
                if (length < 0)
                {
                    json.Append("null");
                    return;
                }

                json.Append('[');
                for (var i = 0; i < length; i++)
                {
                    if (i > 0) json.Append(',');
                    Build(node.Of!, c, json);
                }

                json.Append(']');
                return;
            }

            case 'm':
            {
                var length = c.Shape[c.S++];
                if (length < 0)
                {
                    json.Append("null");
                    return;
                }

                // json.mjs builds a JavaScript object, so the keys come out in its property order.
                var entries = new List<KeyValuePair<string, string>>(length);
                for (var i = 0; i < length; i++)
                {
                    var key = TakeString(c) ?? "null";
                    var item = new StringBuilder();
                    Build(node.Of!, c, item);
                    entries.Add(new KeyValuePair<string, string>(key, item.ToString()));
                }

                json.Append('{');
                var first = true;
                foreach (var entry in JsObjectOrder(entries))
                {
                    if (!first) json.Append(',');
                    first = false;
                    Quote(json, entry.Key);
                    json.Append(':').Append(entry.Value);
                }

                json.Append('}');
                return;
            }

            default:
            {
                if (c.Shape[c.S++] < 0)
                {
                    json.Append("null");
                    return;
                }

                json.Append('{');
                var first = true;
                foreach (var field in node.Fields!)
                {
                    if (!first) json.Append(',');
                    first = false;
                    Quote(json, field.Key);
                    json.Append(':');
                    Build(field.Value, c, json);
                }

                json.Append('}');
                return;
            }
        }
    }

    // s string, n number, b boolean, N nullable number, B nullable boolean, a array, m string-keyed map, o object.
    private sealed class Node
    {
        public Node(char kind)
        {
            Kind = kind;
        }

        public char Kind { get; }

        public Node? Of { get; set; }

        public List<KeyValuePair<string, Node>>? Fields { get; set; }
    }

    private sealed class Columns
    {
        public StringBuilder Text { get; } = new();

        public List<int> Lengths { get; } = new();

        public List<double> Numbers { get; } = new();

        public List<int> Shape { get; } = new();
    }

    private sealed class Cursor
    {
        public Cursor(string text, int[] lengths, double[] numbers, int[] shape)
        {
            Text = text;
            Lengths = lengths;
            Numbers = numbers;
            Shape = shape;
        }

        public string Text { get; }

        public int[] Lengths { get; }

        public double[] Numbers { get; }

        public int[] Shape { get; }

        public int P { get; set; }

        public int L { get; set; }

        public int N { get; set; }

        public int S { get; set; }
    }
}
