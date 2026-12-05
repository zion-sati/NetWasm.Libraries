// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace NetWasm.Browser.Json.Generator;

/// <summary>
/// Generates browser JSON contexts: for each <c>[BrowserJsonSerializable(typeof(T))]</c> on a partial class, a
/// <c>BrowserJsonTypeInfo&lt;T&gt;</c> property holding T's schema and its column reader and writer. The schema and the
/// column order must match <c>build/js/json.mjs</c> and <c>Managed/Json/BrowserJson.Managed.cs</c>. Generated code
/// compiles as C# 8, the default for netstandard2.1 libraries.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class BrowserJsonGenerator : IIncrementalGenerator
{
    private const string SerializableAttribute = "NetWasm.Browser.BrowserJsonSerializableAttribute";
    private const string OptionsAttribute = "NetWasm.Browser.BrowserJsonOptionsAttribute";
    private const string Invariant = "global::System.Globalization.CultureInfo.InvariantCulture";

    private static readonly DiagnosticDescriptor Unsupported = new(
        "NWBJ001", "Type not supported by browser JSON", "'{0}' is not supported by browser JSON: {1}",
        "NetWasm.Browser", DiagnosticSeverity.Error, isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor BadContext = new(
        "NWBJ002", "Invalid browser JSON context", "Browser JSON context '{0}' must be a top-level, non-generic, non-static partial class",
        "NetWasm.Browser", DiagnosticSeverity.Error, isEnabledByDefault: true);

    // Types written as JSON strings: how to parse one from string {0}, and how to format value {0}.
    private static readonly Dictionary<string, (string Parse, string Format)> StringTypes = new()
    {
        ["System.DateTime"] = ("global::System.DateTime.Parse({0}, " + Invariant + ", global::System.Globalization.DateTimeStyles.RoundtripKind)", "{0}.ToString(\"O\", " + Invariant + ")"),
        ["System.DateTimeOffset"] = ("global::System.DateTimeOffset.Parse({0}, " + Invariant + ")", "{0}.ToString(\"O\", " + Invariant + ")"),
        ["System.DateOnly"] = ("global::System.DateOnly.Parse({0}, " + Invariant + ")", "{0}.ToString(\"O\", " + Invariant + ")"),
        ["System.TimeOnly"] = ("global::System.TimeOnly.Parse({0}, " + Invariant + ")", "{0}.ToString(\"O\", " + Invariant + ")"),
        ["System.TimeSpan"] = ("global::System.TimeSpan.Parse({0}, " + Invariant + ")", "{0}.ToString(\"c\", " + Invariant + ")"),
        ["System.Guid"] = ("global::System.Guid.Parse({0})", "{0}.ToString()"),
    };

    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var results = context.SyntaxProvider.ForAttributeWithMetadataName(
            SerializableAttribute,
            static (node, _) => node is ClassDeclarationSyntax,
            static (ctx, _) => new Emitter((INamedTypeSymbol)ctx.TargetSymbol).Emit());

        context.RegisterSourceOutput(results.Collect(), static (spc, all) =>
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var result in all)
            {
                if (!seen.Add(result.HintName))
                {
                    continue;
                }

                foreach (var diagnostic in result.Diagnostics)
                {
                    spc.ReportDiagnostic(diagnostic);
                }

                if (result.Source is not null)
                {
                    spc.AddSource(result.HintName, result.Source);
                }
            }
        });
    }

    /// <summary>What one context generates; equatable so unchanged contexts are not regenerated.</summary>
    private sealed class Result : IEquatable<Result>
    {
        public Result(string hintName, string? source, ImmutableArray<Diagnostic> diagnostics)
        {
            HintName = hintName;
            Source = source;
            Diagnostics = diagnostics;
        }

        public string HintName { get; }

        public string? Source { get; }

        public ImmutableArray<Diagnostic> Diagnostics { get; }

        public bool Equals(Result? other) => other is not null && HintName == other.HintName && Source == other.Source
            && Diagnostics.SequenceEqual(other.Diagnostics);

        public override bool Equals(object? obj) => Equals(obj as Result);

        public override int GetHashCode() => HintName.GetHashCode() ^ (Source?.GetHashCode() ?? 0);
    }

    private enum Kind
    {
        String,
        Boolean,
        Number,
        Enum,
        Text,
        NullableBoolean,
        NullableNumber,
        NullableEnum,
        NullableText,
        Array,
        Map,
        Object,
    }

    private sealed class Shape
    {
        public Kind Kind { get; set; }

        public ITypeSymbol Type { get; set; } = null!;

        /// <summary>The element of an array or map; the underlying type of a nullable.</summary>
        public Shape? Element { get; set; }

        /// <summary>For arrays and maps: "array", "list" or "interface".</summary>
        public string Collection { get; set; } = "";

        public ObjectModel? Object { get; set; }

        /// <summary>The C# number type of a number or enum.</summary>
        public string NumberType { get; set; } = "";

        /// <summary>For types written as strings: the parse and format templates.</summary>
        public (string Parse, string Format) Text { get; set; }
    }

    private sealed class Member
    {
        public string Name { get; set; } = "";

        public string JsonName { get; set; } = "";

        public Shape Shape { get; set; } = null!;

        public int ConstructorIndex { get; set; } = -1;

        public bool InitOnly { get; set; }

        public bool Required { get; set; }

        public bool Settable { get; set; }

        /// <summary>A constructor parameter's default, as C#, used when the JSON lacks the property.</summary>
        public string? ParameterDefault { get; set; }
    }

    private sealed class ObjectModel
    {
        public INamedTypeSymbol Type { get; set; } = null!;

        public int Index { get; set; }

        public List<Member> Members { get; } = new();

        public int ConstructorParameterCount { get; set; }
    }

    private sealed class Emitter
    {
        private readonly INamedTypeSymbol context;
        private readonly Location? location;
        private readonly ImmutableArray<Diagnostic>.Builder diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
        private readonly Dictionary<ITypeSymbol, ObjectModel> objects = new(SymbolEqualityComparer.Default);
        private readonly bool camelCase;
        private int temp;

        public Emitter(INamedTypeSymbol context)
        {
            this.context = context;
            location = context.Locations.FirstOrDefault();
            var options = context.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == OptionsAttribute);
            camelCase = options?.NamedArguments.Any(a => a.Key == "PropertyNaming" && a.Value.Value is int v && v == 1) == true;
        }

        public Result Emit()
        {
            var ns = context.ContainingNamespace.IsGlobalNamespace ? null : context.ContainingNamespace.ToDisplayString();
            var hintName = (ns is null ? "" : ns + ".") + context.Name + ".BrowserJson.g.cs";
            var partial = context.DeclaringSyntaxReferences.All(r => r.GetSyntax() is ClassDeclarationSyntax c && c.Modifiers.Any(m => m.Text == "partial"));
            if (!partial || context.ContainingType is not null || context.IsGenericType || context.IsStatic)
            {
                diagnostics.Add(Diagnostic.Create(BadContext, location, context.Name));
                return new Result(hintName, null, diagnostics.ToImmutable());
            }

            var roots = new List<(Shape Shape, string Property, string Schema)>();
            foreach (var attribute in context.GetAttributes().Where(a => a.AttributeClass?.ToDisplayString() == SerializableAttribute))
            {
                if (attribute.ConstructorArguments.Length != 1 || attribute.ConstructorArguments[0].Value is not ITypeSymbol type)
                {
                    continue;
                }

                var shape = Describe(type);
                if (shape is null)
                {
                    continue;
                }

                var named = attribute.NamedArguments.FirstOrDefault(a => a.Key == "TypeInfoPropertyName").Value.Value as string;
                roots.Add((shape, named ?? PropertyName(type), Schema(shape, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default))));
            }

            if (diagnostics.Count > 0)
            {
                return new Result(hintName, null, diagnostics.ToImmutable());
            }

            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated/> by NetWasm.Browser.Json.Generator");
            sb.AppendLine("#nullable enable annotations");
            sb.AppendLine("#nullable disable warnings");
            var indent = "";
            if (ns is not null)
            {
                sb.Append("namespace ").AppendLine(ns);
                sb.AppendLine("{");
                indent = "    ";
            }

            sb.Append(indent).Append("partial class ").Append(context.Name).AppendLine(" : global::NetWasm.Browser.BrowserJsonContext");
            sb.Append(indent).AppendLine("{");
            var body = indent + "    ";
            sb.Append(body).AppendLine("/// <summary>The context's shared instance.</summary>");
            sb.Append(body).Append("public static ").Append(context.Name).Append(" Default { get; } = new ").Append(context.Name).AppendLine("();");
            for (var i = 0; i < roots.Count; i++)
            {
                var (shape, property, schema) = roots[i];
                var type = Name(shape.Type);
                var info = "global::NetWasm.Browser.BrowserJsonTypeInfo<" + type + ">";
                sb.AppendLine();
                sb.Append(body).Append("private ").Append(info).Append("? __").Append(property).AppendLine(";");
                sb.AppendLine();
                sb.Append(body).Append("/// <summary>Browser JSON for <c>").Append(Escape(shape.Type.ToDisplayString())).AppendLine("</c>.</summary>");
                sb.Append(body).Append("public ").Append(info).Append(' ').Append(property).Append(" => __").Append(property)
                  .Append(" ?? (__").Append(property).Append(" = new ").Append(info).Append('(').Append(Literal(schema))
                  .Append(", __ReadRoot").Append(i).Append(", __WriteRoot").Append(i).AppendLine("));");
                sb.AppendLine();
                sb.Append(body).Append("private static ").Append(type).Append(" __ReadRoot").Append(i).AppendLine("(global::NetWasm.Browser.BrowserJsonReader r)");
                sb.Append(body).AppendLine("{");
                sb.Append(body).Append("    ").Append(type).AppendLine(" value = default!;");
                sb.Append(body).AppendLine("    bool present;");
                ReadInto(sb, shape, "value", "present", body + "    ");
                sb.Append(body).AppendLine("    return value;");
                sb.Append(body).AppendLine("}");
                sb.AppendLine();
                sb.Append(body).Append("private static void __WriteRoot").Append(i).Append("(global::NetWasm.Browser.BrowserJsonWriter w, ").Append(type).AppendLine(" value)");
                sb.Append(body).AppendLine("{");
                WriteValue(sb, shape, "value", body + "    ");
                sb.Append(body).AppendLine("}");
            }

            foreach (var model in objects.Values.OrderBy(m => m.Index))
            {
                EmitObject(sb, model, body);
            }

            sb.Append(indent).AppendLine("}");
            if (ns is not null)
            {
                sb.AppendLine("}");
            }

            return new Result(hintName, sb.ToString(), diagnostics.ToImmutable());
        }

        private Shape? Describe(ITypeSymbol type)
        {
            if (type.SpecialType == SpecialType.System_String)
            {
                return new Shape { Kind = Kind.String, Type = type };
            }

            if (type.SpecialType == SpecialType.System_Boolean)
            {
                return new Shape { Kind = Kind.Boolean, Type = type };
            }

            if (IsNumber(type))
            {
                return new Shape { Kind = Kind.Number, Type = type, NumberType = Name(type) };
            }

            if (type is INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } underlying })
            {
                return new Shape { Kind = Kind.Enum, Type = type, NumberType = Name(underlying) };
            }

            if (StringTypes.TryGetValue(type.ToDisplayString(), out var text))
            {
                return new Shape { Kind = Kind.Text, Type = type, Text = text };
            }

            if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
            {
                var inner = Describe(nullable.TypeArguments[0]);
                if (inner is null)
                {
                    return null;
                }

                var kind = inner.Kind switch
                {
                    Kind.Boolean => Kind.NullableBoolean,
                    Kind.Number => Kind.NullableNumber,
                    Kind.Enum => Kind.NullableEnum,
                    Kind.Text => Kind.NullableText,
                    _ => (Kind?)null,
                };
                return kind is null
                    ? Fail(type, "only nullable numbers, booleans, enums, dates, times and GUIDs are supported")
                    : new Shape { Kind = kind.Value, Type = type, Element = inner, NumberType = inner.NumberType, Text = inner.Text };
            }

            // byte[] is a base64 string, as System.Text.Json writes it.
            if (type is IArrayTypeSymbol { Rank: 1, ElementType.SpecialType: SpecialType.System_Byte })
            {
                return new Shape { Kind = Kind.Text, Type = type, Text = ("global::System.Convert.FromBase64String({0})", "global::System.Convert.ToBase64String({0})") };
            }

            if (type is IArrayTypeSymbol array)
            {
                if (array.Rank != 1)
                {
                    return Fail(type, "only one-dimensional arrays are supported");
                }

                var element = Describe(array.ElementType);
                return element is null ? null : new Shape { Kind = Kind.Array, Type = type, Element = element, Collection = "array" };
            }

            if (type is INamedTypeSymbol { IsGenericType: true } generic)
            {
                var definition = generic.OriginalDefinition.ToDisplayString();
                if (generic.TypeArguments.Length == 1)
                {
                    var collection = definition switch
                    {
                        "System.Collections.Generic.List<T>" => "list",
                        "System.Collections.Generic.IList<T>" or "System.Collections.Generic.ICollection<T>" or "System.Collections.Generic.IReadOnlyList<T>"
                            or "System.Collections.Generic.IReadOnlyCollection<T>" or "System.Collections.Generic.IEnumerable<T>" => "interface",
                        _ => null,
                    };
                    if (collection is not null)
                    {
                        var element = Describe(generic.TypeArguments[0]);
                        return element is null ? null : new Shape { Kind = Kind.Array, Type = type, Element = element, Collection = collection };
                    }
                }

                if (generic.TypeArguments.Length == 2)
                {
                    var collection = definition switch
                    {
                        "System.Collections.Generic.Dictionary<TKey, TValue>" => "list",
                        "System.Collections.Generic.IDictionary<TKey, TValue>" or "System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>" => "interface",
                        _ => null,
                    };
                    if (collection is not null)
                    {
                        if (generic.TypeArguments[0].SpecialType != SpecialType.System_String)
                        {
                            return Fail(type, "dictionary keys must be strings");
                        }

                        var element = Describe(generic.TypeArguments[1]);
                        return element is null ? null : new Shape { Kind = Kind.Map, Type = type, Element = element, Collection = collection };
                    }
                }
            }

            if (type is INamedTypeSymbol named && (named.TypeKind == TypeKind.Class || named.TypeKind == TypeKind.Struct) && !named.IsAbstract
                && !named.IsGenericType && named.SpecialType == SpecialType.None)
            {
                var model = DescribeObject(named);
                return model is null ? null : new Shape { Kind = Kind.Object, Type = type, Object = model };
            }

            return Fail(type, "only strings, booleans, numbers, enums, dates, times, GUIDs, byte arrays, their nullable forms, arrays, lists, string-keyed dictionaries and plain classes or structs are supported");
        }

        private ObjectModel? DescribeObject(INamedTypeSymbol type)
        {
            if (objects.TryGetValue(type, out var existing))
            {
                return existing;
            }

            var model = new ObjectModel { Type = type, Index = objects.Count };
            objects[type] = model;

            // Base properties first; a derived property hides a base one of the same name.
            var properties = new List<IPropertySymbol>();
            for (var t = type; t is not null && t.SpecialType != SpecialType.System_Object; t = t.BaseType)
            {
                var declared = t.GetMembers().OfType<IPropertySymbol>()
                    .Where(p => !p.IsStatic && !p.IsIndexer && p.DeclaredAccessibility == Accessibility.Public
                        && p.GetMethod is { DeclaredAccessibility: Accessibility.Public } && !p.GetAttributes().Any(IsJsonIgnore)
                        && !properties.Any(seen => seen.Name == p.Name))
                    .ToList();
                properties.InsertRange(0, declared);
            }

            var constructors = type.InstanceConstructors.Where(c => c.DeclaredAccessibility == Accessibility.Public).ToList();
            var constructor = constructors.FirstOrDefault(c => c.Parameters.Length == 0) ?? constructors.OrderByDescending(c => c.Parameters.Length).FirstOrDefault();
            if (constructor is null)
            {
                Fail(type, "it needs a public parameterless or positional constructor");
                return null;
            }

            foreach (var parameter in constructor.Parameters)
            {
                if (!properties.Any(p => string.Equals(p.Name, parameter.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    Fail(type, "constructor parameter '" + parameter.Name + "' has no matching public property");
                    return null;
                }
            }

            model.ConstructorParameterCount = constructor.Parameters.Length;
            foreach (var property in properties)
            {
                var shape = Describe(property.Type);
                if (shape is null)
                {
                    return null;
                }

                var parameterIndex = -1;
                for (var i = 0; i < constructor.Parameters.Length; i++)
                {
                    if (string.Equals(constructor.Parameters[i].Name, property.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        parameterIndex = i;
                    }
                }

                string? parameterDefault = null;
                if (parameterIndex >= 0 && constructor.Parameters[parameterIndex] is { HasExplicitDefaultValue: true } optional)
                {
                    parameterDefault = optional.ExplicitDefaultValue is null
                        ? "default(" + Name(optional.Type) + ")"
                        : "(" + Name(optional.Type) + ")(" + SymbolDisplay.FormatPrimitive(optional.ExplicitDefaultValue, quoteStrings: true, useHexadecimalNumbers: false) + ")";
                }

                var setter = property.SetMethod is { DeclaredAccessibility: Accessibility.Public } publicSetter ? publicSetter : null;
                var initOnly = parameterIndex < 0 && (setter is { IsInitOnly: true } || property.IsRequired);
                model.Members.Add(new Member
                {
                    Name = property.Name,
                    JsonName = JsonName(property),
                    Shape = shape,
                    ConstructorIndex = parameterIndex,
                    InitOnly = initOnly,
                    Required = parameterIndex < 0 && property.IsRequired,
                    Settable = parameterIndex < 0 && !initOnly && setter is not null,
                    ParameterDefault = parameterDefault,
                });
            }

            return model;
        }

        private string Schema(Shape shape, HashSet<ITypeSymbol> path)
        {
            switch (shape.Kind)
            {
                case Kind.String: case Kind.Text: case Kind.NullableText: return "s";
                case Kind.Boolean: return "b";
                case Kind.Number: case Kind.Enum: return "n";
                case Kind.NullableBoolean: return "b?";
                case Kind.NullableNumber: case Kind.NullableEnum: return "n?";
                case Kind.Array: return "[" + Schema(shape.Element!, path) + "]";
                case Kind.Map: return "<" + Schema(shape.Element!, path) + ">";
                default:
                    var model = shape.Object!;
                    if (!path.Add(model.Type))
                    {
                        Fail(model.Type, "recursive types are not supported");
                        return "s";
                    }

                    var schema = "{" + string.Join(",", model.Members.Select(m => Uri.EscapeDataString(m.JsonName) + ":" + Schema(m.Shape, path))) + "}";
                    path.Remove(model.Type);
                    return schema;
            }
        }

        // Reads a value of the shape into target; present is set to whether the JSON had it.
        private void ReadInto(StringBuilder sb, Shape shape, string target, string present, string indent)
        {
            var t = "__" + temp++;
            switch (shape.Kind)
            {
                case Kind.String:
                    sb.Append(indent).Append(present).Append(" = r.TryReadString(out var ").Append(t).AppendLine(");");
                    sb.Append(indent).Append(target).Append(" = ").Append(t).AppendLine("!;");
                    break;
                case Kind.Boolean:
                    sb.Append(indent).Append(present).Append(" = r.TryReadBoolean(out var ").Append(t).AppendLine(");");
                    sb.Append(indent).Append(target).Append(" = ").Append(t).AppendLine(";");
                    break;
                case Kind.Number:
                    sb.Append(indent).Append(present).Append(" = r.TryReadNumber(out var ").Append(t).AppendLine(");");
                    // A missing number is NaN: convert only what is there (decimal throws on NaN).
                    sb.Append(indent).Append(target).Append(" = ").Append(present).Append(" ? unchecked((").Append(shape.NumberType).Append(')').Append(t)
                      .Append(") : default(").Append(Name(shape.Type)).AppendLine(");");
                    break;
                case Kind.Enum:
                    sb.Append(indent).Append(present).Append(" = r.TryReadNumber(out var ").Append(t).AppendLine(");");
                    sb.Append(indent).Append(target).Append(" = ").Append(present).Append(" ? (").Append(Name(shape.Type)).Append(")unchecked((").Append(shape.NumberType)
                      .Append(')').Append(t).Append(") : default(").Append(Name(shape.Type)).AppendLine(");");
                    break;
                case Kind.Text:
                    sb.Append(indent).Append(present).Append(" = r.TryReadString(out var ").Append(t).AppendLine(");");
                    sb.Append(indent).Append(target).Append(" = ").Append(t).Append(" == null ? default(").Append(Name(shape.Type)).Append(") : ")
                      .Append(string.Format(shape.Text.Parse, t)).AppendLine(";");
                    break;
                case Kind.NullableBoolean:
                    sb.Append(indent).Append(present).Append(" = r.TryReadNullableBoolean(out var ").Append(t).AppendLine(");");
                    sb.Append(indent).Append(target).Append(" = ").Append(t).AppendLine(";");
                    break;
                case Kind.NullableNumber:
                case Kind.NullableEnum:
                {
                    var inner = Name(shape.Element!.Type);
                    var convert = shape.Kind == Kind.NullableEnum ? "(" + inner + ")unchecked((" + shape.NumberType + ")" : "unchecked((" + shape.NumberType + ")";
                    sb.Append(indent).Append(present).Append(" = r.TryReadNullableNumber(out var ").Append(t).AppendLine(");");
                    sb.Append(indent).Append(target).Append(" = ").Append(t).Append(".HasValue ? (").Append(inner).Append("?)").Append(convert)
                      .Append(t).AppendLine(".GetValueOrDefault()) : null;");
                    break;
                }

                case Kind.NullableText:
                    sb.Append(indent).Append(present).Append(" = r.TryReadString(out var ").Append(t).AppendLine(");");
                    sb.Append(indent).Append(target).Append(" = ").Append(t).Append(" == null ? (").Append(Name(shape.Element!.Type)).Append("?)null : ")
                      .Append(string.Format(shape.Text.Parse, t)).AppendLine(";");
                    break;
                case Kind.Array:
                case Kind.Map:
                {
                    var map = shape.Kind == Kind.Map;
                    var element = Name(shape.Element!.Type);
                    var length = t + "length";
                    var items = t + "items";
                    var inner = indent + "    ";
                    sb.Append(indent).Append("var ").Append(length).AppendLine(" = r.ReadArray();");
                    sb.Append(indent).Append(present).Append(" = ").Append(length).AppendLine(" != -2;");
                    sb.Append(indent).Append("if (").Append(length).Append(" < 0) ").Append(target).AppendLine(" = default!;");
                    sb.Append(indent).AppendLine("else");
                    sb.Append(indent).AppendLine("{");
                    if (map)
                    {
                        sb.Append(inner).Append("var ").Append(items).Append(" = new global::System.Collections.Generic.Dictionary<string, ").Append(element)
                          .Append(">(").Append(length).AppendLine(");");
                    }
                    else if (shape.Collection == "array")
                    {
                        sb.Append(inner).Append("var ").Append(items).Append(" = new ").Append(ArrayOf(element, length)).AppendLine(";");
                    }
                    else
                    {
                        sb.Append(inner).Append("var ").Append(items).Append(" = new global::System.Collections.Generic.List<").Append(element).Append(">(").Append(length).AppendLine(");");
                    }

                    sb.Append(inner).Append("for (var ").Append(t).Append("i = 0; ").Append(t).Append("i < ").Append(length).Append("; ").Append(t).AppendLine("i++)");
                    sb.Append(inner).AppendLine("{");
                    if (map)
                    {
                        sb.Append(inner).Append("    r.TryReadString(out var ").Append(t).AppendLine("key);");
                    }

                    sb.Append(inner).Append("    ").Append(element).Append(' ').Append(t).AppendLine("item = default!;");
                    sb.Append(inner).Append("    bool ").Append(t).AppendLine("has;");
                    ReadInto(sb, shape.Element!, t + "item", t + "has", inner + "    ");
                    if (map)
                    {
                        sb.Append(inner).Append("    ").Append(items).Append('[').Append(t).Append("key ?? \"null\"] = ").Append(t).AppendLine("item;");
                    }
                    else if (shape.Collection == "array")
                    {
                        sb.Append(inner).Append("    ").Append(items).Append('[').Append(t).Append("i] = ").Append(t).AppendLine("item;");
                    }
                    else
                    {
                        sb.Append(inner).Append("    ").Append(items).Append(".Add(").Append(t).AppendLine("item);");
                    }

                    sb.Append(inner).AppendLine("}");
                    sb.Append(inner).Append(target).Append(" = ").Append(items).AppendLine(";");
                    sb.Append(indent).AppendLine("}");
                    break;
                }

                case Kind.Object:
                {
                    var state = t + "state";
                    sb.Append(indent).Append("var ").Append(state).AppendLine(" = r.ReadObject();");
                    sb.Append(indent).Append(present).Append(" = ").Append(state).AppendLine(" != -2;");
                    sb.Append(indent).Append(target).Append(" = ").Append(state).Append(" == 1 ? __Read").Append(shape.Object!.Index).AppendLine("(r) : default!;");
                    break;
                }
            }
        }

        private void WriteValue(StringBuilder sb, Shape shape, string value, string indent)
        {
            var t = "__" + temp++;
            switch (shape.Kind)
            {
                case Kind.String:
                    sb.Append(indent).Append("w.WriteString(").Append(value).AppendLine(");");
                    break;
                case Kind.Boolean:
                    sb.Append(indent).Append("w.WriteBoolean(").Append(value).AppendLine(");");
                    break;
                case Kind.Number:
                    sb.Append(indent).Append("w.WriteNumber((double)").Append(value).AppendLine(");");
                    break;
                case Kind.Enum:
                    sb.Append(indent).Append("w.WriteNumber((double)(").Append(shape.NumberType).Append(')').Append(value).AppendLine(");");
                    break;
                case Kind.Text when shape.Type.IsReferenceType:
                    sb.Append(indent).Append("var ").Append(t).Append(" = ").Append(value).AppendLine(";");
                    sb.Append(indent).Append("w.WriteString(").Append(t).Append(" is null ? null : ").Append(string.Format(shape.Text.Format, t)).AppendLine(");");
                    break;
                case Kind.Text:
                    sb.Append(indent).Append("w.WriteString(").Append(string.Format(shape.Text.Format, value)).AppendLine(");");
                    break;
                case Kind.NullableBoolean:
                    sb.Append(indent).Append("w.WriteNullableBoolean(").Append(value).AppendLine(");");
                    break;
                case Kind.NullableNumber:
                case Kind.NullableEnum:
                {
                    var cast = shape.Kind == Kind.NullableEnum ? "(double?)(" + shape.NumberType + ")" : "(double?)";
                    sb.Append(indent).Append("var ").Append(t).Append(" = ").Append(value).AppendLine(";");
                    sb.Append(indent).Append("w.WriteNullableNumber(").Append(t).Append(".HasValue ? ").Append(cast).Append(t).AppendLine(".GetValueOrDefault() : null);");
                    break;
                }

                case Kind.NullableText:
                    sb.Append(indent).Append("var ").Append(t).Append(" = ").Append(value).AppendLine(";");
                    sb.Append(indent).Append("w.WriteString(").Append(t).Append(".HasValue ? ").Append(string.Format(shape.Text.Format, t + ".GetValueOrDefault()"))
                      .AppendLine(" : null);");
                    break;
                case Kind.Array:
                case Kind.Map:
                {
                    var map = shape.Kind == Kind.Map;
                    sb.Append(indent).Append("var ").Append(t).Append(" = ").Append(value).AppendLine(";");
                    sb.Append(indent).Append("if (").Append(t).AppendLine(" is null) w.WriteArray(-1);");
                    sb.Append(indent).AppendLine("else");
                    sb.Append(indent).AppendLine("{");
                    var list = t;
                    if (shape.Collection == "interface" && !map)
                    {
                        list = t + "list";
                        sb.Append(indent).Append("    var ").Append(list).Append(" = new global::System.Collections.Generic.List<").Append(Name(shape.Element!.Type))
                          .Append(">(").Append(t).AppendLine(");");
                    }

                    sb.Append(indent).Append("    w.WriteArray(").Append(list).Append(shape.Collection == "array" ? ".Length" : ".Count").AppendLine(");");
                    sb.Append(indent).Append("    foreach (var ").Append(t).Append("item in ").Append(list).AppendLine(")");
                    sb.Append(indent).AppendLine("    {");
                    if (map)
                    {
                        sb.Append(indent).Append("        w.WriteString(").Append(t).AppendLine("item.Key);");
                        WriteValue(sb, shape.Element!, t + "item.Value", indent + "        ");
                    }
                    else
                    {
                        WriteValue(sb, shape.Element!, t + "item", indent + "        ");
                    }

                    sb.Append(indent).AppendLine("    }");
                    sb.Append(indent).AppendLine("}");
                    break;
                }

                case Kind.Object:
                    if (shape.Type.IsValueType)
                    {
                        sb.Append(indent).AppendLine("w.WriteObject(true);");
                        sb.Append(indent).Append("__Write").Append(shape.Object!.Index).Append("(w, ").Append(value).AppendLine(");");
                    }
                    else
                    {
                        sb.Append(indent).Append("var ").Append(t).Append(" = ").Append(value).AppendLine(";");
                        sb.Append(indent).Append("w.WriteObject(!(").Append(t).AppendLine(" is null));");
                        sb.Append(indent).Append("if (!(").Append(t).Append(" is null)) __Write").Append(shape.Object!.Index).Append("(w, ").Append(t).AppendLine(");");
                    }

                    break;
            }
        }

        private void EmitObject(StringBuilder sb, ObjectModel model, string indent)
        {
            var type = Name(model.Type);
            var body = indent + "    ";
            sb.AppendLine();
            sb.Append(indent).Append("private static ").Append(type).Append(" __Read").Append(model.Index).AppendLine("(global::NetWasm.Browser.BrowserJsonReader r)");
            sb.Append(indent).AppendLine("{");
            for (var i = 0; i < model.Members.Count; i++)
            {
                var member = model.Members[i];
                sb.Append(body).Append(Name(member.Shape.Type)).Append(" p").Append(i).AppendLine(" = default!;");
                sb.Append(body).Append("bool h").Append(i).AppendLine(";");
                ReadInto(sb, member.Shape, "p" + i, "h" + i, body);
            }

            var arguments = new string[model.ConstructorParameterCount];
            for (var i = 0; i < model.Members.Count; i++)
            {
                var member = model.Members[i];
                if (member.ConstructorIndex >= 0)
                {
                    arguments[member.ConstructorIndex] = member.ParameterDefault is null ? "p" + i : "h" + i + " ? p" + i + " : " + member.ParameterDefault;
                }
            }

            // init-only properties the JSON lacks keep their initial values, read from an instance built without them
            // (only when one is missing); required properties are always set, as C# demands.
            var construct = "new " + type + "(" + string.Join(", ", arguments) + ")";
            var members = model.Members.Select((m, i) => (Member: m, Index: i)).ToList();
            var required = members.Where(x => x.Member.InitOnly && x.Member.Required).Select(x => x.Member.Name + " = p" + x.Index).ToList();
            var optionalInit = members.Where(x => x.Member.InitOnly && !x.Member.Required).ToList();
            var requiredInitializer = required.Count > 0 ? " { " + string.Join(", ", required) + " }" : "";
            if (optionalInit.Count > 0)
            {
                sb.Append(body).Append("var __d = ");
                if (!model.Type.IsValueType)
                {
                    sb.Append('(').Append(string.Join(" && ", optionalInit.Select(x => "h" + x.Index))).Append(") ? null : ");
                }

                sb.Append(construct).Append(requiredInitializer).AppendLine(";");
            }

            var initializers = required.Concat(optionalInit.Select(x => x.Member.Name + " = h" + x.Index + " ? p" + x.Index + " : __d." + x.Member.Name)).ToList();
            sb.Append(body).Append("var value = ").Append(construct);
            if (initializers.Count > 0)
            {
                sb.Append(" { ").Append(string.Join(", ", initializers)).Append(" }");
            }

            sb.AppendLine(";");
            for (var i = 0; i < model.Members.Count; i++)
            {
                if (model.Members[i].Settable)
                {
                    sb.Append(body).Append("if (h").Append(i).Append(") value.").Append(model.Members[i].Name).Append(" = p").Append(i).AppendLine(";");
                }
            }

            sb.Append(body).AppendLine("return value;");
            sb.Append(indent).AppendLine("}");
            sb.AppendLine();
            sb.Append(indent).Append("private static void __Write").Append(model.Index).Append("(global::NetWasm.Browser.BrowserJsonWriter w, ").Append(type).AppendLine(" value)");
            sb.Append(indent).AppendLine("{");
            foreach (var member in model.Members)
            {
                WriteValue(sb, member.Shape, "value." + member.Name, body);
            }

            sb.Append(indent).AppendLine("}");
        }

        private Shape? Fail(ITypeSymbol type, string reason)
        {
            diagnostics.Add(Diagnostic.Create(Unsupported, location, type.ToDisplayString(), reason));
            return null;
        }

        private string JsonName(IPropertySymbol property)
        {
            var named = property.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "System.Text.Json.Serialization.JsonPropertyNameAttribute");
            if (named?.ConstructorArguments.Length == 1 && named.ConstructorArguments[0].Value is string name)
            {
                return name;
            }

            return camelCase ? CamelCase(property.Name) : property.Name;
        }

        // System.Text.Json's camelCase: lower the leading run of capitals, keeping the last before a lower-case letter.
        private static string CamelCase(string name)
        {
            if (name.Length == 0 || !char.IsUpper(name[0]))
            {
                return name;
            }

            var chars = name.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                if (i == 1 && !char.IsUpper(chars[i]))
                {
                    break;
                }

                var hasNext = i + 1 < chars.Length;
                if (i > 0 && hasNext && !char.IsUpper(chars[i + 1]))
                {
                    if (chars[i + 1] == ' ')
                    {
                        chars[i] = char.ToLowerInvariant(chars[i]);
                    }

                    break;
                }

                chars[i] = char.ToLowerInvariant(chars[i]);
            }

            return new string(chars);
        }

        // [JsonIgnore] alone (or with Condition = Always) drops the property; other conditions keep it.
        private static bool IsJsonIgnore(AttributeData attribute) =>
            attribute.AttributeClass?.ToDisplayString() == "System.Text.Json.Serialization.JsonIgnoreAttribute"
            && attribute.NamedArguments.All(a => a.Key != "Condition" || a.Value.Value is int condition && condition == 1);

        private static bool IsNumber(ITypeSymbol type) => type.SpecialType is SpecialType.System_Byte or SpecialType.System_SByte
            or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32
            or SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_Single or SpecialType.System_Double
            or SpecialType.System_Decimal;

        private static string Name(ITypeSymbol type) =>
            type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        // new T[n] for an element that is itself an array puts the new dimension first: new int[n][].
        private static string ArrayOf(string element, string length)
        {
            var bracket = element.IndexOf('[');
            return bracket < 0 ? element + "[" + length + "]" : element.Substring(0, bracket) + "[" + length + "]" + element.Substring(bracket);
        }

        private static string PropertyName(ITypeSymbol type) => type switch
        {
            IArrayTypeSymbol array => PropertyName(array.ElementType) + "Array",
            INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable => "Nullable" + PropertyName(nullable.TypeArguments[0]),
            INamedTypeSymbol { IsGenericType: true } generic => generic.Name + string.Concat(generic.TypeArguments.Select(PropertyName)),
            _ => type.Name,
        };

        private static string Escape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        private static string Literal(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }
}
