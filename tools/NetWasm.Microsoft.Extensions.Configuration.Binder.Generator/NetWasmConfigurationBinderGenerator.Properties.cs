// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace NetWasm.Microsoft.Extensions.Configuration.Binder.Generator;

// The properties of a bound type as upstream's binder finds them by reflection (its GetAllProperties): the type's own,
// then each base type's, instance and static, public and not.
public sealed partial class NetWasmConfigurationBinderGenerator
{
    // A property upstream's BindProperty may bind, with the accessors reflection reports for it: those it declares.
    private sealed class BoundProperty
    {
        public BoundProperty(IPropertySymbol property, IMethodSymbol getter, IMethodSymbol? setter)
        {
            Property = property;
            Getter = getter;
            Setter = setter;
        }

        public IPropertySymbol Property { get; }

        public IMethodSymbol Getter { get; }

        public IMethodSymbol? Setter { get; }

        public string Name => Property.Name;

        public bool IsStatic => Property.IsStatic;

        public bool PublicGetter => Getter.DeclaredAccessibility == Accessibility.Public;

        public bool PublicSetter => Setter is { DeclaredAccessibility: Accessibility.Public };

        // Whether generated code names the accessor itself; a non-public or init-only one, or one obsolete as an error,
        // is reached through an UnsafeAccessor, as reflection calls it.
        public bool DirectGetter => PublicGetter && !IsObsoleteError(Property) && !IsObsoleteError(Getter);

        public bool DirectSetter => PublicSetter && !Setter!.IsInitOnly && !IsObsoleteError(Property) && !IsObsoleteError(Setter);

        public bool Ignored => Property.GetAttributes().Any(attribute =>
            attribute.AttributeClass?.ToDisplayString() == "Microsoft.Extensions.Configuration.ConfigurationIgnoreAttribute");

        // Upstream's BindProperty calls a writable property's setter with the value its getter returned when binding
        // set none. That is unobservable for an auto-property, whose accessors have no bodies, so none is emitted there.
        public bool SetterObservable => !IsPlain(Property.GetMethod) || !IsPlain(Property.SetMethod);

        private static bool IsPlain(IMethodSymbol? accessor) =>
            accessor is { DeclaringSyntaxReferences.Length: > 0 } &&
            accessor.DeclaringSyntaxReferences.All(reference =>
                reference.GetSyntax() is AccessorDeclarationSyntax { Body: null, ExpressionBody: null } or ParameterSyntax);
    }

    // The properties BindProperty binds, as GetAllProperties lists them: every property the type and each base type
    // declare, except an override with a setter, which the property it overrides stands for. Not indexers, with a
    // getter, of a type binding can hold and generated code can name. A property a derived type hides with `new`
    // binds too, under the same key.
    private static List<BoundProperty> BindableProperties(INamedTypeSymbol type, IAssemblySymbol assembly)
    {
        var properties = new List<BoundProperty>();
        foreach (INamedTypeSymbol declaring in DeclaringTypes(type))
        {
            foreach (IPropertySymbol property in declaring.GetMembers().OfType<IPropertySymbol>())
            {
                if (property.IsIndexer || property.SetMethod is { IsOverride: true } || property.GetMethod is not { } getter) continue;
                if (property.ReturnsByRef || property.ReturnsByRefReadonly || IsUnsupported(property.Type) ||
                    !IsNameable(property.Type, assembly) || declaring.TypeKind == TypeKind.Interface && property.IsStatic)
                    continue;
                properties.Add(new BoundProperty(property, getter, property.SetMethod));
            }
        }
        return properties;
    }

    // The names ErrorOnUnknownConfiguration accepts: every property GetAllProperties lists (indexers, statics,
    // non-public ones and explicit interface implementations, which name their interface, included), each under its
    // configuration key.
    private static IEnumerable<string> PropertyKeys(INamedTypeSymbol type) => DeclaringTypes(type)
        .SelectMany(declaring => declaring.GetMembers().OfType<IPropertySymbol>())
        .Select(PropertyKey)
        .Distinct();

    // The property names a constructor's parameters must match (ignoring case), as DoAllParametersHaveEquivalentProperties
    // reads them: every property except those [ConfigurationIgnore] marks.
    private static IEnumerable<string> ConstructorPropertyNames(INamedTypeSymbol type) => DeclaringTypes(type)
        .SelectMany(declaring => declaring.GetMembers().OfType<IPropertySymbol>())
        .Where(property => !property.GetAttributes().Any(attribute =>
            attribute.AttributeClass?.ToDisplayString() == "Microsoft.Extensions.Configuration.ConfigurationIgnoreAttribute"))
        .Select(property => property.MetadataName);

    // The type and its base types, as GetAllProperties walks them; an interface and the interfaces it extends.
    private static IEnumerable<INamedTypeSymbol> DeclaringTypes(INamedTypeSymbol type)
    {
        if (type.TypeKind == TypeKind.Interface)
        {
            yield return type;
            foreach (INamedTypeSymbol inherited in type.AllInterfaces) yield return inherited;
            yield break;
        }
        for (INamedTypeSymbol? current = type;
             current is not null && current.SpecialType != SpecialType.System_Object;
             current = current.BaseType)
        {
            yield return current;
        }
    }

    // The section a property binds from: its [ConfigurationKeyName], unless that is blank, or its name.
    private static string PropertyKey(IPropertySymbol property)
    {
        foreach (AttributeData attribute in property.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() == "Microsoft.Extensions.Configuration.ConfigurationKeyNameAttribute" &&
                attribute.ConstructorArguments.Length == 1)
            {
                return attribute.ConstructorArguments[0].Value is string name && !string.IsNullOrWhiteSpace(name) ? name : property.MetadataName;
            }
        }
        return property.MetadataName;
    }

    private static bool IsObsoleteError(ISymbol symbol) => symbol.GetAttributes().Any(attribute =>
        attribute.AttributeClass?.ToDisplayString() == "System.ObsoleteAttribute" &&
        attribute.ConstructorArguments.Length >= 2 && attribute.ConstructorArguments[1].Value is true);

    // Whether code in the assembly can name the type: every type in it public, or visible to the assembly.
    private static bool IsNameable(ITypeSymbol type, IAssemblySymbol assembly)
    {
        switch (type)
        {
            case IArrayTypeSymbol array:
                return IsNameable(array.ElementType, assembly);
            case INamedTypeSymbol named:
                for (INamedTypeSymbol? current = named; current is not null; current = current.ContainingType)
                {
                    if (current.DeclaredAccessibility == Accessibility.Public) continue;
                    if (current.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedOrInternal &&
                        (SymbolEqualityComparer.Default.Equals(current.ContainingAssembly, assembly) || current.ContainingAssembly.GivesAccessTo(assembly)))
                        continue;
                    return false;
                }
                return named.TypeArguments.All(argument => IsNameable(argument, assembly));
            default:
                return type.TypeKind != TypeKind.TypeParameter;
        }
    }
}
