// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace NetWasm.Microsoft.Extensions.Configuration.Binder.Generator;

// How upstream's binder treats each type: a value its TypeConverter converts, the configuration section itself, a
// dictionary, a set, a collection or an object whose properties bind, or one binding leaves alone.
public sealed partial class NetWasmConfigurationBinderGenerator
{
    private enum Kind
    {
        Value,
        Section,
        Dictionary,
        Set,
        Collection,
        Object,
        Unsupported,
    }

    private static Kind KindOf(ITypeSymbol type)
    {
        if (IsValue(type)) return Kind.Value;
        if (Name(type) == "Microsoft.Extensions.Configuration.IConfigurationSection") return Kind.Section;
        if (IsUnsupported(type)) return Kind.Unsupported;
        if (DictionaryTypes(type) is not null) return Kind.Dictionary;
        if (SetElement(type) is not null) return Kind.Set;
        if (CollectionElement(type) is not null) return Kind.Collection;
        return ObjectOf(type) is not null ? Kind.Object : Kind.Unsupported;
    }

    // The class, struct or interface whose properties bind: the type itself, or the struct a nullable wraps.
    private static INamedTypeSymbol? ObjectOf(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
            return nullable.TypeArguments[0] is INamedTypeSymbol { TypeKind: TypeKind.Struct } underlying ? underlying : null;
        return type is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct or TypeKind.Interface } named ? named : null;
    }

    private static bool IsNullable(ITypeSymbol type) => type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

    // Types binding cannot hold, as upstream's source generator lists them (Parser's IsUnsupportedType and its root
    // checks): pointers, ref structs, type parameters, native integers, reflection and serialization members, delegates
    // and arrays of more than one dimension. Upstream's reflection binder reaches them only through configuration no
    // program writes, and generated code could not name some of them.
    private static bool IsUnsupported(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable) type = nullable.TypeArguments[0];
        if (type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer or TypeKind.TypeParameter or TypeKind.Error or TypeKind.Delegate ||
            type.IsRefLikeType || type.SpecialType is SpecialType.System_IntPtr or SpecialType.System_UIntPtr or SpecialType.System_Void)
            return true;
        if (type is IArrayTypeSymbol array) return array.Rank > 1 || IsUnsupported(array.ElementType);
        for (ITypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            if (Name(current) is "System.Reflection.MemberInfo" or "System.Reflection.ParameterInfo" or "System.Delegate" or
                "System.Runtime.Serialization.SerializationInfo")
                return true;
        }
        return false;
    }

    // The types upstream's TypeDescriptor converts from a string: its intrinsic converters, enums, nullables of
    // them and any type a [TypeConverter] names.
    private static bool IsValue(ITypeSymbol type) => IsIntrinsicValue(type) || ConvertedObjectOf(type) is not null ||
        ConverterOf(type) is not null;

    // A class or struct a [TypeConverter] converts from a value; given children instead, upstream's BindInstance binds
    // it as any other object.
    private static INamedTypeSymbol? ConvertedObjectOf(ITypeSymbol type) =>
        ObjectOf(type) is { } objectType && !IsIntrinsicValue(objectType) && ConverterOf(objectType) is not null ? objectType : null;

    // The types upstream's TypeDescriptor has intrinsic converters for, enums and nullables of them.
    private static bool IsIntrinsicValue(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable) return IsIntrinsicValue(nullable.TypeArguments[0]);
        if (type.TypeKind == TypeKind.Enum) return true;
        switch (type.SpecialType)
        {
            case SpecialType.System_String:
            case SpecialType.System_Object:
            case SpecialType.System_Boolean:
            case SpecialType.System_Char:
            case SpecialType.System_SByte:
            case SpecialType.System_Byte:
            case SpecialType.System_Int16:
            case SpecialType.System_UInt16:
            case SpecialType.System_Int32:
            case SpecialType.System_UInt32:
            case SpecialType.System_Int64:
            case SpecialType.System_UInt64:
            case SpecialType.System_Single:
            case SpecialType.System_Double:
            case SpecialType.System_Decimal:
            case SpecialType.System_DateTime:
                return true;
        }
        return Name(type) is "System.DateTimeOffset" or "System.DateOnly" or "System.TimeOnly" or "System.TimeSpan" or "System.Guid"
            or "System.Uri" or "System.Version" or "System.Half" or "System.Int128" or "System.UInt128" or "System.Globalization.CultureInfo";
    }

    // The converter a [TypeConverter(typeof(...))] on the type or a base names, as TypeDescriptor finds it.
    private static INamedTypeSymbol? ConverterOf(ITypeSymbol type)
    {
        for (ITypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            foreach (AttributeData attribute in current.GetAttributes())
            {
                if (attribute.AttributeClass?.ToDisplayString() == "System.ComponentModel.TypeConverterAttribute" &&
                    attribute.ConstructorArguments.Length == 1 && attribute.ConstructorArguments[0].Value is INamedTypeSymbol converter)
                    return converter;
            }
        }
        return null;
    }

    // The enum a type is, or that a nullable type wraps.
    private static INamedTypeSymbol? EnumOf(ITypeSymbol type) => type switch
    {
        INamedTypeSymbol { TypeKind: TypeKind.Enum } named => named,
        INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable =>
            nullable.TypeArguments[0] as INamedTypeSymbol is { TypeKind: TypeKind.Enum } underlying ? underlying : null,
        _ => null,
    };

    // A dictionary's key and value types: Dictionary, IDictionary or IReadOnlyDictionary, or a collection class's
    // IDictionary<TKey, TValue>.
    private static (ITypeSymbol Key, ITypeSymbol Value)? DictionaryTypes(ITypeSymbol type) =>
        (IsGenericCollection(type, 2, DictionaryNames) ?? Implemented(type, 2)) is { } named
            ? (named.TypeArguments[0], named.TypeArguments[1])
            : null;

    // A set's element type: HashSet, SortedSet, ISet or IReadOnlySet.
    private static ITypeSymbol? SetElement(ITypeSymbol type) => IsGenericCollection(type, 1, SetNames)?.TypeArguments[0];

    // A collection's element type: a one-dimensional array, List, IList, ICollection, IEnumerable, IReadOnlyList,
    // IReadOnlyCollection, or a collection class's ICollection<T>.
    private static ITypeSymbol? CollectionElement(ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol { Rank: 1 } array) return array.ElementType;
        return (IsGenericCollection(type, 1, CollectionNames) ?? Implemented(type, 1))?.TypeArguments[0];
    }

    private static readonly string[] DictionaryNames = { "Dictionary", "IDictionary", "IReadOnlyDictionary" };

    private static readonly string[] SetNames = { "HashSet", "SortedSet", "ISet", "IReadOnlySet" };

    private static readonly string[] CollectionNames = { "List", "IList", "ICollection", "IEnumerable", "IReadOnlyList", "IReadOnlyCollection" };

    // For a class, struct or interface the names above do not cover, the interface upstream's BindInstance binds it
    // through once it holds an instance (FindOpenGenericInterface): the first IDictionary<TKey, TValue> it implements,
    // else the first ICollection<T>. Upstream creates such a class as any other type.
    private static INamedTypeSymbol? CollectionInterfaceOf(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct or TypeKind.Interface } named ||
            IsGenericCollection(named, 2, DictionaryNames) is not null || IsGenericCollection(named, 1, SetNames) is not null ||
            IsGenericCollection(named, 1, CollectionNames) is not null)
            return null;
        return named.AllInterfaces.FirstOrDefault(candidate => IsGenericCollection(candidate, 2, "IDictionary") is not null) ??
            named.AllInterfaces.FirstOrDefault(candidate => IsGenericCollection(candidate, 1, "ICollection") is not null);
    }

    private static INamedTypeSymbol? Implemented(ITypeSymbol type, int arity) =>
        CollectionInterfaceOf(type) is { Arity: var found } implemented && found == arity ? implemented : null;

    private static INamedTypeSymbol? IsGenericCollection(ITypeSymbol type, int arity, params string[] names) =>
        type is INamedTypeSymbol named && named.TypeArguments.Length == arity &&
        named.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic" && System.Array.IndexOf(names, named.Name) >= 0
            ? named
            : null;

    // Upstream's BindInstance replaces an array, IEnumerable<T>, IReadOnlyCollection<T> or IReadOnlyList<T> with a new
    // array after what it held, where it adds to any other collection.
    private static bool IsAppended(ITypeSymbol type) =>
        type is IArrayTypeSymbol || IsGenericCollection(type, 1, "IEnumerable", "IReadOnlyList", "IReadOnlyCollection") is not null;

    // Upstream's BindDictionary and BindDictionaryInterface bind only string, enum and integer keys; BindSet, behind a
    // set interface, only string and enum elements.
    private static bool IsBindableKey(ITypeSymbol key) => key.TypeKind == TypeKind.Enum || IntegerKey(key) is not null ||
        key.SpecialType == SpecialType.System_String;

    private static bool IsBindableSetElement(ITypeSymbol element) =>
        element.TypeKind == TypeKind.Enum || element.SpecialType == SpecialType.System_String;

    // The Convert method upstream's Convert.ChangeType reaches for an integer key, which reads it in the current culture.
    private static string? IntegerKey(ITypeSymbol key) => key.SpecialType switch
    {
        SpecialType.System_SByte => "ToSByte",
        SpecialType.System_Byte => "ToByte",
        SpecialType.System_Int16 => "ToInt16",
        SpecialType.System_UInt16 => "ToUInt16",
        SpecialType.System_Int32 => "ToInt32",
        SpecialType.System_UInt32 => "ToUInt32",
        SpecialType.System_Int64 => "ToInt64",
        SpecialType.System_UInt64 => "ToUInt64",
        _ => null,
    };

    private static string Display(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    // A type's name without its nullable annotation, as "System.Uri" for Uri?.
    private static string Name(ITypeSymbol type) =>
        type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString();

    private static string Identity(ITypeSymbol type) =>
        type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    // A member name as an identifier, a keyword escaped.
    private static string Identifier(string name) => SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;
}
