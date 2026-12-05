// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.ComponentModel;
using System.Globalization;

namespace Microsoft.Extensions.Configuration;

// The conversions of a configuration value, each what upstream's binder gets from the type's TypeConverter with an
// invariant string: integers also in hexadecimal ("0x", "&h" or "#"), dates and times empty as their minimum, enums by
// name or number ignoring case, a byte[] from base64. A failure is upstream's InvalidOperationException naming the
// value, its path and the type. Generated binding calls the one each property needs, so a program compiles only those.
public static partial class ConfigurationBinder
{
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool ParseBoolean(string value, string? path) =>
        Convert(value, path, static text => bool.Parse(text.Trim()));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static char ParseChar(string value, string? path) => Convert(value, path, static text =>
    {
        if (text.Length > 1) text = text.Trim();
        return text.Length switch
        {
            0 => '\0',
            1 => text[0],
            _ => throw new FormatException($"{text} is not a valid value for Char."),
        };
    });

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static sbyte ParseSByte(string value, string? path) =>
        Integer(value, path, static (text, styles) => sbyte.Parse(text, styles, CultureInfo.InvariantCulture));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static byte ParseByte(string value, string? path) =>
        Integer(value, path, static (text, styles) => byte.Parse(text, styles, CultureInfo.InvariantCulture));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static short ParseInt16(string value, string? path) =>
        Integer(value, path, static (text, styles) => short.Parse(text, styles, CultureInfo.InvariantCulture));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ushort ParseUInt16(string value, string? path) =>
        Integer(value, path, static (text, styles) => ushort.Parse(text, styles, CultureInfo.InvariantCulture));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static int ParseInt32(string value, string? path) =>
        Integer(value, path, static (text, styles) => int.Parse(text, styles, CultureInfo.InvariantCulture));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static uint ParseUInt32(string value, string? path) =>
        Integer(value, path, static (text, styles) => uint.Parse(text, styles, CultureInfo.InvariantCulture));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static long ParseInt64(string value, string? path) =>
        Integer(value, path, static (text, styles) => long.Parse(text, styles, CultureInfo.InvariantCulture));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ulong ParseUInt64(string value, string? path) =>
        Integer(value, path, static (text, styles) => ulong.Parse(text, styles, CultureInfo.InvariantCulture));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static float ParseSingle(string value, string? path) => Convert(value, path, static text =>
        Number(text, "Single", static trimmed => float.Parse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture)));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static double ParseDouble(string value, string? path) => Convert(value, path, static text =>
        Number(text, "Double", static trimmed => double.Parse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture)));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static decimal ParseDecimal(string value, string? path) => Convert(value, path, static text =>
        Number(text, "Decimal", static trimmed => decimal.Parse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture)));

    // HalfConverter's: a floating-point number, no hexadecimal.
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Half ParseHalf(string value, string? path) => Convert(value, path, static text =>
        Number(text, "Half", static trimmed => Half.Parse(trimmed, CultureInfo.InvariantCulture)));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Int128 ParseInt128(string value, string? path) =>
        Integer(value, path, static (text, styles) => Int128.Parse(text, styles, CultureInfo.InvariantCulture));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static UInt128 ParseUInt128(string value, string? path) =>
        Integer(value, path, static (text, styles) => UInt128.Parse(text, styles, CultureInfo.InvariantCulture));

    // CultureInfoConverter's with an invariant string: empty or "(Default)" is the invariant culture, otherwise the
    // culture of that name, or the first whose name starts with it. The converter first reads a culture's English
    // display name as its name (its CultureInfoMapper). NetWasm: globalization is invariant-only, so of those display
    // names only the invariant culture's names a culture that exists, and only it is read here; any other fails as its
    // culture name does.
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static CultureInfo ParseCultureInfo(string value, string? path) => Convert(value, path, static text =>
    {
        if (text.Length == 0 || text == "(Default)" || text == "Invariant Language (Invariant Country)") return CultureInfo.InvariantCulture;
        try
        {
            return new CultureInfo(text);
        }
        catch (CultureNotFoundException)
        {
        }
        foreach (CultureInfo culture in CultureInfo.GetCultures(CultureTypes.AllCultures))
        {
            if (culture.Name.StartsWith(text, StringComparison.CurrentCulture)) return culture;
        }
        throw new ArgumentException($"The {text} culture cannot be converted to a CultureInfo object on this computer.", nameof(value));
    });

    // A type whose [TypeConverter] converts it, through that converter with an invariant string.
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static T ParseWithConverter<T>(TypeConverter converter, string value, string? path)
    {
        ArgumentNullException.ThrowIfNull(converter);
        return Convert(value, path, text => (T)converter.ConvertFromInvariantString(text)!);
    }

    // Upstream's TryConvertValue for a type a [TypeConverter] names: a converter that cannot convert from a string
    // converts nothing, and the section binds as an object.
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryParseWithConverter<T>(TypeConverter converter, string value, string? path, out T result)
    {
        ArgumentNullException.ThrowIfNull(converter);
        if (!converter.CanConvertFrom(typeof(string)))
        {
            result = default!;
            return false;
        }
        result = Convert(value, path, text => (T)converter.ConvertFromInvariantString(text)!);
        return true;
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static DateTime ParseDateTime(string value, string? path) => Convert(value, path, static text =>
        text.Trim() is { Length: > 0 } trimmed ? DateTime.Parse(trimmed, CultureInfo.InvariantCulture) : DateTime.MinValue);

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static DateTimeOffset ParseDateTimeOffset(string value, string? path) => Convert(value, path, static text =>
        text.Trim() is { Length: > 0 } trimmed
            ? DateTimeOffset.Parse(trimmed, CultureInfo.InvariantCulture)
            : DateTimeOffset.MinValue);

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static DateOnly ParseDateOnly(string value, string? path) => Convert(value, path, static text =>
        text.Trim() is { Length: > 0 } trimmed ? DateOnly.Parse(trimmed, CultureInfo.InvariantCulture) : DateOnly.MinValue);

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static TimeOnly ParseTimeOnly(string value, string? path) => Convert(value, path, static text =>
        text.Trim() is { Length: > 0 } trimmed ? TimeOnly.Parse(trimmed, CultureInfo.InvariantCulture) : TimeOnly.MinValue);

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static TimeSpan ParseTimeSpan(string value, string? path) =>
        Convert(value, path, static text => TimeSpan.Parse(text.Trim(), CultureInfo.InvariantCulture));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Guid ParseGuid(string value, string? path) => Convert(value, path, static text => new Guid(text.Trim()));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Uri? ParseUri(string value, string? path) =>
        Convert(value, path, static text => text.Length == 0 ? null : new Uri(text, UriKind.RelativeOrAbsolute));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Version ParseVersion(string value, string? path) => Convert(value, path, static text => Version.Parse(text));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static byte[] ParseBase64(string value, string? path) =>
        Convert(value, path, static text => System.Convert.FromBase64String(text));

    // EnumConverter's: a name, a number or a comma-separated list of either, ignoring case; a failure is its
    // FormatException naming the value and the enum.
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static TEnum ParseEnum<TEnum>(string value, string? path)
        where TEnum : struct, Enum => Convert(value, path, static text =>
        {
            try
            {
                return Enum.Parse<TEnum>(text.Trim(), ignoreCase: true);
            }
            catch (Exception exception)
            {
                throw new FormatException($"{text} is not a valid value for {typeof(TEnum).Name}.", exception);
            }
        });

    // A value of T for GetValue<T>, where the generator registers T's conversion, as for an enum.
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void RegisterValue<T>(Func<string, string?, T> parse)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ValueRegistry<T>.Parse = parse;
    }

    // GetValue<T>'s conversion. Each test of T is a constant once T is closed, so an instantiation keeps only its own.
    private static T? ConvertValue<T>(string value, string? path)
    {
        if (typeof(T) == typeof(string) || typeof(T) == typeof(object)) return (T)(object)value;
        if (ValueRegistry<T>.Parse is { } registered) return registered(value, path);
        // A nullable value type's empty value is null, as upstream's binder reads it.
        if (Nullable.GetUnderlyingType(typeof(T)) is not null && value.Length == 0) return default;
        if (typeof(T) == typeof(bool) || typeof(T) == typeof(bool?)) return (T)(object)ParseBoolean(value, path);
        if (typeof(T) == typeof(char) || typeof(T) == typeof(char?)) return (T)(object)ParseChar(value, path);
        if (typeof(T) == typeof(sbyte) || typeof(T) == typeof(sbyte?)) return (T)(object)ParseSByte(value, path);
        if (typeof(T) == typeof(byte) || typeof(T) == typeof(byte?)) return (T)(object)ParseByte(value, path);
        if (typeof(T) == typeof(short) || typeof(T) == typeof(short?)) return (T)(object)ParseInt16(value, path);
        if (typeof(T) == typeof(ushort) || typeof(T) == typeof(ushort?)) return (T)(object)ParseUInt16(value, path);
        if (typeof(T) == typeof(int) || typeof(T) == typeof(int?)) return (T)(object)ParseInt32(value, path);
        if (typeof(T) == typeof(uint) || typeof(T) == typeof(uint?)) return (T)(object)ParseUInt32(value, path);
        if (typeof(T) == typeof(long) || typeof(T) == typeof(long?)) return (T)(object)ParseInt64(value, path);
        if (typeof(T) == typeof(ulong) || typeof(T) == typeof(ulong?)) return (T)(object)ParseUInt64(value, path);
        if (typeof(T) == typeof(float) || typeof(T) == typeof(float?)) return (T)(object)ParseSingle(value, path);
        if (typeof(T) == typeof(double) || typeof(T) == typeof(double?)) return (T)(object)ParseDouble(value, path);
        if (typeof(T) == typeof(decimal) || typeof(T) == typeof(decimal?)) return (T)(object)ParseDecimal(value, path);
        if (typeof(T) == typeof(DateTime) || typeof(T) == typeof(DateTime?)) return (T)(object)ParseDateTime(value, path);
        if (typeof(T) == typeof(DateTimeOffset) || typeof(T) == typeof(DateTimeOffset?))
            return (T)(object)ParseDateTimeOffset(value, path);
        if (typeof(T) == typeof(DateOnly) || typeof(T) == typeof(DateOnly?)) return (T)(object)ParseDateOnly(value, path);
        if (typeof(T) == typeof(TimeOnly) || typeof(T) == typeof(TimeOnly?)) return (T)(object)ParseTimeOnly(value, path);
        if (typeof(T) == typeof(TimeSpan) || typeof(T) == typeof(TimeSpan?)) return (T)(object)ParseTimeSpan(value, path);
        if (typeof(T) == typeof(Guid) || typeof(T) == typeof(Guid?)) return (T)(object)ParseGuid(value, path);
        if (typeof(T) == typeof(Half) || typeof(T) == typeof(Half?)) return (T)(object)ParseHalf(value, path);
        if (typeof(T) == typeof(Int128) || typeof(T) == typeof(Int128?)) return (T)(object)ParseInt128(value, path);
        if (typeof(T) == typeof(UInt128) || typeof(T) == typeof(UInt128?)) return (T)(object)ParseUInt128(value, path);
        if (typeof(T) == typeof(CultureInfo)) return (T)(object)ParseCultureInfo(value, path);
        if (typeof(T) == typeof(Uri)) return (T)(object?)ParseUri(value, path)!;
        if (typeof(T) == typeof(Version)) return (T)(object)ParseVersion(value, path);
        if (typeof(T) == typeof(byte[])) return (T)(object)ParseBase64(value, path);
        throw new NotSupportedException(
            $"ConfigurationBinder.GetValue<T> converts {typeof(T)} only once the NetWasm configuration binding generator registers it.");
    }

    // GetValue(Type)'s conversion: what generated code registers for the types calls name with typeof (enums, types a
    // [TypeConverter] names, and types no converter reads, which convert to null as upstream's do), then the types
    // GetValue<T> converts, each test of the type a comparison.
    [EditorBrowsable(EditorBrowsableState.Never)]
    public delegate bool ValueConverter(Type type, string value, string? path, out object? result);

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void RegisterValues(ValueConverter converter)
    {
        ArgumentNullException.ThrowIfNull(converter);
        ValueConverters.All.Add(converter);
    }

    private static object? ConvertValue(Type type, string value, string? path)
    {
        if (type == typeof(string) || type == typeof(object)) return value;
        foreach (ValueConverter converter in ValueConverters.All)
        {
            if (converter(type, value, path, out object? result)) return result;
        }
        bool empty;
        if (Is<bool>(type, value, out empty)) return empty ? null : ParseBoolean(value, path);
        if (Is<char>(type, value, out empty)) return empty ? null : ParseChar(value, path);
        if (Is<sbyte>(type, value, out empty)) return empty ? null : ParseSByte(value, path);
        if (Is<byte>(type, value, out empty)) return empty ? null : ParseByte(value, path);
        if (Is<short>(type, value, out empty)) return empty ? null : ParseInt16(value, path);
        if (Is<ushort>(type, value, out empty)) return empty ? null : ParseUInt16(value, path);
        if (Is<int>(type, value, out empty)) return empty ? null : ParseInt32(value, path);
        if (Is<uint>(type, value, out empty)) return empty ? null : ParseUInt32(value, path);
        if (Is<long>(type, value, out empty)) return empty ? null : ParseInt64(value, path);
        if (Is<ulong>(type, value, out empty)) return empty ? null : ParseUInt64(value, path);
        if (Is<float>(type, value, out empty)) return empty ? null : ParseSingle(value, path);
        if (Is<double>(type, value, out empty)) return empty ? null : ParseDouble(value, path);
        if (Is<decimal>(type, value, out empty)) return empty ? null : ParseDecimal(value, path);
        if (Is<DateTime>(type, value, out empty)) return empty ? null : ParseDateTime(value, path);
        if (Is<DateTimeOffset>(type, value, out empty)) return empty ? null : ParseDateTimeOffset(value, path);
        if (Is<DateOnly>(type, value, out empty)) return empty ? null : ParseDateOnly(value, path);
        if (Is<TimeOnly>(type, value, out empty)) return empty ? null : ParseTimeOnly(value, path);
        if (Is<TimeSpan>(type, value, out empty)) return empty ? null : ParseTimeSpan(value, path);
        if (Is<Guid>(type, value, out empty)) return empty ? null : ParseGuid(value, path);
        if (Is<Half>(type, value, out empty)) return empty ? null : ParseHalf(value, path);
        if (Is<Int128>(type, value, out empty)) return empty ? null : ParseInt128(value, path);
        if (Is<UInt128>(type, value, out empty)) return empty ? null : ParseUInt128(value, path);
        if (type == typeof(CultureInfo)) return ParseCultureInfo(value, path);
        if (type == typeof(Uri)) return ParseUri(value, path);
        if (type == typeof(Version)) return ParseVersion(value, path);
        if (type == typeof(byte[])) return ParseBase64(value, path);
        throw new NotSupportedException(
            $"ConfigurationBinder.GetValue(Type) converts {type} only where the NetWasm configuration binding generator sees the type: pass typeof({type}).");
    }

    // Whether the type is T or T?; a nullable's empty value is null, as upstream's binder reads it.
    private static bool Is<T>(Type type, string value, out bool empty)
        where T : struct
    {
        bool nullable = type == typeof(T?);
        empty = nullable && value.Length == 0;
        return nullable || type == typeof(T);
    }

    private static T Integer<T>(string value, string? path, Func<string, NumberStyles, T> parse) => Convert(value, path, text =>
        Number(text, typeof(T).Name, trimmed =>
            trimmed.StartsWith('#') ? parse(trimmed[1..], NumberStyles.HexNumber)
            : trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("&h", StringComparison.OrdinalIgnoreCase)
                ? parse(trimmed[2..], NumberStyles.HexNumber)
                : parse(trimmed, NumberStyles.Integer)));

    // BaseNumberConverter's: the trimmed text, a failure reported as an ArgumentException naming the type.
    private static T Number<T>(string value, string typeName, Func<string, T> parse)
    {
        string text = value.Trim();
        try
        {
            return parse(text);
        }
        catch (Exception exception)
        {
            throw new ArgumentException($"{text} is not a valid value for {typeName}.", nameof(value), exception);
        }
    }

    private static T Convert<T>(string value, string? path, Func<string, T> parse)
    {
        try
        {
            return parse(value);
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"Failed to convert configuration value '{value}' at '{path}' to type '{typeof(T)}'.", exception);
        }
    }

    private static class ValueConverters
    {
        internal static readonly System.Collections.Generic.List<ValueConverter> All = new();
    }

    private static class ValueRegistry<T>
    {
        internal static Func<string, string?, T>? Parse;
    }
}
