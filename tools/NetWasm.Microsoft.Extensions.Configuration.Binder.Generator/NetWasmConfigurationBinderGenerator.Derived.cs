// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace NetWasm.Microsoft.Extensions.Configuration.Binder.Generator;

// The run-time types an instance of a bound class or interface can have. Upstream's BindProperties binds the properties
// of instance.GetType(), so generated code tests an instance's type against each class and struct the program can
// name that derives from the bound class or implements the bound interface.
public sealed partial class NetWasmConfigurationBinderGenerator
{
    private sealed class DerivedTypes
    {
        // Microsoft's framework and Microsoft.Extensions assemblies, NetWasm's builds of them included, by public key
        // token and by name. They hold no subclasses of a program's types, and their own subclasses of their base types
        // are not types a program binds, so they are not searched.
        private static readonly HashSet<string> MicrosoftKeys = new(System.StringComparer.Ordinal)
        {
            "b03f5f7f11d50a3a", "b77a5c561934e089", "cc7b13ffcd2ddd51", "7cec85d7bea7798e", "adb9793829ddae60", "31bf3856ad364e35",
        };

        private static readonly IReadOnlyList<INamedTypeSymbol> None = new List<INamedTypeSymbol>();

        private readonly IAssemblySymbol _assembly;
        private readonly Dictionary<ISymbol, List<INamedTypeSymbol>> _nameable = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ISymbol, List<INamedTypeSymbol>> _unnameable = new(SymbolEqualityComparer.Default);

        // One walk over the compilation's types and those of the assemblies it references, linear in the types and
        // their base types and interfaces.
        public DerivedTypes(Compilation compilation)
        {
            _assembly = compilation.Assembly;
            Index(_assembly, declaredHere: true);
            foreach (IAssemblySymbol referenced in compilation.SourceModule.ReferencedAssemblySymbols)
            {
                if (!IsMicrosoft(referenced)) Index(referenced, declaredHere: false);
            }
            foreach (List<INamedTypeSymbol> types in _nameable.Values) types.Sort(ByName);
            foreach (List<INamedTypeSymbol> types in _unnameable.Values) types.Sort(ByName);
        }

        // The concrete classes and structs generated code can name that derive from the class or implement the interface.
        public IReadOnlyList<INamedTypeSymbol> Of(INamedTypeSymbol type) =>
            _nameable.TryGetValue(type, out List<INamedTypeSymbol>? types) ? types : None;

        // Those the compilation declares that generated code cannot name: types nested where it cannot reach them, and
        // generic type definitions.
        public IReadOnlyList<INamedTypeSymbol> UnnameableOf(INamedTypeSymbol type) =>
            _unnameable.TryGetValue(type, out List<INamedTypeSymbol>? types) ? types : None;

        private static int ByName(INamedTypeSymbol left, INamedTypeSymbol right) =>
            string.CompareOrdinal(Identity(left), Identity(right));

        private static bool IsMicrosoft(IAssemblySymbol assembly)
        {
            string name = assembly.Identity.Name;
            return MicrosoftKeys.Contains(Token(assembly)) || name is "System" or "mscorlib" or "netstandard" ||
                name.StartsWith("System.", System.StringComparison.Ordinal) || name.StartsWith("Microsoft.", System.StringComparison.Ordinal);
        }

        private static string Token(IAssemblySymbol assembly)
        {
            var token = new System.Text.StringBuilder();
            foreach (byte value in assembly.Identity.PublicKeyToken) token.Append(value.ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
            return token.ToString();
        }

        private void Index(IAssemblySymbol assembly, bool declaredHere)
        {
            var pending = new Stack<INamespaceOrTypeSymbol>();
            pending.Push(assembly.GlobalNamespace);
            while (pending.Count > 0)
            {
                INamespaceOrTypeSymbol current = pending.Pop();
                if (current is INamespaceSymbol space)
                {
                    foreach (INamespaceOrTypeSymbol member in space.GetMembers()) pending.Push(member);
                    continue;
                }
                var type = (INamedTypeSymbol)current;
                foreach (INamedTypeSymbol nested in type.GetTypeMembers()) pending.Push(nested);
                Add(type, declaredHere);
            }
        }

        private void Add(INamedTypeSymbol type, bool declaredHere)
        {
            if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct) || type.IsAbstract || type.IsStatic || type.IsRefLikeType ||
                !type.CanBeReferencedByName)
                return;
            bool nameable = IsGenericFree(type) && IsNameable(type, _assembly);
            if (!nameable && !declaredHere) return;
            Dictionary<ISymbol, List<INamedTypeSymbol>> index = nameable ? _nameable : _unnameable;
            for (INamedTypeSymbol? current = type.BaseType;
                 current is not null && current.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType);
                 current = current.BaseType)
            {
                Add(index, current, type);
            }
            foreach (INamedTypeSymbol implemented in type.AllInterfaces) Add(index, implemented, type);
        }

        private static void Add(Dictionary<ISymbol, List<INamedTypeSymbol>> index, INamedTypeSymbol bound, INamedTypeSymbol type)
        {
            if (!index.TryGetValue(bound, out List<INamedTypeSymbol>? types)) index.Add(bound, types = new List<INamedTypeSymbol>());
            types.Add(type);
        }

        // A type with no type parameters of its own or of a type containing it, which code can name as it is.
        private static bool IsGenericFree(INamedTypeSymbol type)
        {
            for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
            {
                if (current.TypeParameters.Length > 0) return false;
            }
            return true;
        }
    }
}
