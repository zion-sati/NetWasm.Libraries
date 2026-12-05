// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace NetWasm.Microsoft.Extensions.Configuration.Binder.Generator;

public sealed partial class NetWasmConfigurationBinderGenerator
{
    // Writes the binding code: for each requested type, what ConfigurationBinder.Get<T> and Bind<T> run, and for each
    // object reached, Bind_N (create, then bind) and Apply_N (bind an existing instance). Every member binds from its
    // section as upstream's BindInstance binds it.
    private sealed class Emitter
    {
        private const string Binder = "global::Microsoft.Extensions.Configuration.ConfigurationBinder.";
        private const string ConfigurationType = "global::Microsoft.Extensions.Configuration.IConfiguration";
        private const string SectionType = "global::Microsoft.Extensions.Configuration.IConfigurationSection";
        private const string OptionsType = "global::Microsoft.Extensions.Configuration.BinderOptions";
        private const string ListType = "global::System.Collections.Generic.List<";
        private const string Parameters = "(" + ConfigurationType + " configuration, " + OptionsType + " options";

        private readonly List<Root> _roots;
        private readonly List<ITypeSymbol> _values;
        private readonly List<ITypeSymbol> _typeValues;
        private readonly UnseenCalls _unseen;
        private readonly Compilation _compilation;
        private readonly IAssemblySymbol _assembly;
        private DerivedTypes? _derived;
        private readonly Dictionary<string, IReadOnlyList<INamedTypeSymbol>> _dispatch = new();
        private readonly List<INamedTypeSymbol> _objects = new();
        private readonly Dictionary<string, int> _ids = new();
        private readonly List<INamedTypeSymbol> _collections = new();
        private readonly Dictionary<string, int> _collectionIds = new();
        private readonly HashSet<string> _nonPublic = new();
        private readonly HashSet<string> _optionSensitive;
        private readonly StringBuilder _accessors = new();
        private readonly Dictionary<string, string> _accessorNames = new();
        private int _next;
        private bool _bindsAny;
        private bool _anyBindsNonPublic;

        public Emitter(List<Root> roots, List<ITypeSymbol> values, List<ITypeSymbol> typeValues, UnseenCalls unseen, Compilation compilation)
        {
            _roots = roots;
            _values = values;
            _typeValues = typeValues;
            _unseen = unseen;
            _compilation = compilation;
            _assembly = compilation.Assembly;
            foreach (Root root in roots)
            {
                Visit(root.Type, root.NonPublic);
                if (root.NonPublic && root.Type is INamedTypeSymbol { TypeKind: TypeKind.Interface } && KindOf(root.Type) is Kind.Dictionary or Kind.Set or Kind.Collection)
                    _anyBindsNonPublic = true;
            }
            // An instance that binds by its run-time type wherever any type binds (BindAny), or a Get or Bind whose type
            // the generator cannot see, reached from a call that may set BindNonPublicProperties, may be of any type the
            // program binds, so every such type binds its non-public properties too.
            if (_anyBindsNonPublic || unseen.NonPublic)
            {
                for (int index = 0; index < _objects.Count; index++) VisitObject(_objects[index], nonPublic: true);
            }
            _optionSensitive = OptionSensitiveObjects();
        }

        // The value types nothing here can convert, by name.
        public SortedSet<string> Unsupported { get; } = new(System.StringComparer.Ordinal);

        // Types the compilation declares that derive from or implement a bound class or interface but that generated
        // code cannot name, with that bound type.
        public List<(INamedTypeSymbol Type, INamedTypeSymbol Bound)> Unnameable { get; } = new();

        // A binding point, as upstream's BindingPoint holds one: an expression reading the value it holds (null for a
        // new point, which holds none), how a new value is set (null when the point is read-only), and whether the
        // setter also receives the value the point holds when binding sets none, as upstream's BindProperty calls it.
        private sealed class Point
        {
            public Point(string? current, System.Func<string, string>? set, bool keepsCurrent = false)
            {
                Current = current;
                Set = set;
                KeepsCurrent = keepsCurrent;
            }

            public string? Current { get; }

            public System.Func<string, string>? Set { get; }

            public bool KeepsCurrent { get; }

            public bool Settable => Set is not null;
        }

        public string Emit()
        {
            var body = new StringBuilder();
            for (int index = 0; index < _roots.Count; index++) EmitRoot(body, _roots[index].Type, _roots[index].NonPublic, index);
            bool getsByType = _unseen.Get || _roots.Exists(root => root.GetsByType);
            bool bindsByType = _unseen.Bind || _roots.Exists(root => root.BindsByType);
            if (getsByType || bindsByType)
            {
                EmitGetByType(body);
                EmitBindByType(body);
            }
            if (_typeValues.Count > 0) EmitConvertByType(body);
            foreach (INamedTypeSymbol objectType in _objects) EmitObject(body, objectType);
            foreach (INamedTypeSymbol collectionType in _collections) EmitCreate(body, collectionType);
            if (_bindsAny) EmitBindAny(body);

            var writer = new StringBuilder();
            writer.AppendLine("#nullable enable");
            // The generated code names every member it binds, and a bound type may mark one obsolete under any
            // diagnostic id; the application decides about that where it binds the type, so the generated code
            // raises no warnings of its own (errors still report).
            writer.AppendLine("#pragma warning disable");
            writer.AppendLine("namespace Generated;");
            writer.AppendLine("internal static class NetWasmGeneratedConfigurationBinding");
            writer.AppendLine("{");
            writer.AppendLine("    [global::System.Runtime.CompilerServices.ModuleInitializer]");
            writer.AppendLine("    internal static void Register()");
            writer.AppendLine("    {");
            for (int index = 0; index < _roots.Count; index++)
            {
                writer.Append("        " + Binder + "Register<").Append(Display(_roots[index].Type)).Append(">(GetRoot_").Append(index)
                    .Append(", BindRoot_").Append(index).AppendLine(");");
            }
            foreach (ITypeSymbol value in _values)
            {
                writer.Append("        " + Binder + "RegisterValue<")
                    .Append(Display(value)).Append(">(static (value, path) => ").Append(Convert(value)).AppendLine(");");
            }
            if (getsByType || bindsByType) writer.AppendLine("        " + Binder + "RegisterTypes(GetByType, BindByType);");
            if (_typeValues.Count > 0) writer.AppendLine("        " + Binder + "RegisterValues(ConvertByType);");
            writer.AppendLine("    }");
            writer.Append(body);
            writer.Append(_accessors);
            writer.AppendLine("}");
            return writer.ToString();
        }

        private string Fresh(string prefix) => prefix + "_" + _next++;

        private void Visit(ITypeSymbol type, bool nonPublic)
        {
            switch (KindOf(type))
            {
                case Kind.Value when ConvertedObjectOf(type) is { } converted:
                    VisitObject(converted, nonPublic);
                    break;
                case Kind.Value when type.SpecialType == SpecialType.System_Object:
                    _anyBindsNonPublic |= nonPublic;
                    break;
                case Kind.Object:
                    VisitObject(ObjectOf(type)!, nonPublic);
                    break;
                case Kind.Dictionary:
                    VisitCollectionClass(type, nonPublic);
                    Visit(DictionaryTypes(type)!.Value.Value, nonPublic);
                    break;
                case Kind.Set:
                    Visit(SetElement(type)!, nonPublic);
                    break;
                case Kind.Collection:
                    VisitCollectionClass(type, nonPublic);
                    Visit(CollectionElement(type)!, nonPublic);
                    break;
            }
        }

        // A collection class is created as upstream's CreateInstance creates any type, its constructor's parameters
        // bound from their sections.
        private void VisitCollectionClass(ITypeSymbol type, bool nonPublic)
        {
            if (CollectionInterfaceOf(type) is null) return;
            var named = (INamedTypeSymbol)type;
            string identity = Identity(named);
            if (_collectionIds.ContainsKey(identity)) return;
            _collectionIds.Add(identity, _collections.Count);
            _collections.Add(named);
            if (BindingConstructor(named) is { } constructor)
            {
                foreach (IParameterSymbol parameter in constructor.Parameters) Visit(parameter.Type, nonPublic);
            }
        }

        // Upstream applies BindNonPublicProperties at every depth, so a type reached from a call that may set it binds
        // its non-public properties too, and so do the types they reach. An instance of a class that is not sealed, or
        // of an interface, binds the properties of its run-time type, so the classes and structs deriving from it or
        // implementing it are reached too.
        private void VisitObject(INamedTypeSymbol type, bool nonPublic)
        {
            string identity = Identity(type);
            if (_ids.ContainsKey(identity))
            {
                if (!nonPublic || !_nonPublic.Add(identity)) return;
            }
            else
            {
                _ids.Add(identity, _objects.Count);
                _objects.Add(type);
                if (nonPublic) _nonPublic.Add(identity);
                if (Dispatches(type))
                {
                    _derived ??= new DerivedTypes(_compilation);
                    _dispatch.Add(identity, _derived.Of(type));
                    foreach (INamedTypeSymbol unnameable in _derived.UnnameableOf(type)) Unnameable.Add((unnameable, type));
                }
            }
            if (_dispatch.TryGetValue(identity, out IReadOnlyList<INamedTypeSymbol>? derived))
            {
                foreach (INamedTypeSymbol candidate in derived) VisitObject(candidate, nonPublic);
            }
            if (!BindsOwnProperties(type)) return;
            foreach (BoundProperty property in BindableProperties(type, _assembly))
            {
                if (!property.Ignored && (property.PublicGetter || nonPublic)) Visit(property.Property.Type, nonPublic);
            }
            if (BindingConstructor(type) is { } constructor)
            {
                foreach (IParameterSymbol parameter in constructor.Parameters) Visit(parameter.Type, nonPublic);
            }
        }

        // Whether an instance held where the type binds can be of another type: a class that is not sealed, or an
        // interface.
        private static bool Dispatches(INamedTypeSymbol type) =>
            type.TypeKind == TypeKind.Interface || type.TypeKind == TypeKind.Class && !type.IsSealed && !type.IsStatic;

        // Whether an instance's run-time type can be the type itself, whose properties Apply_N binds: not an interface
        // or an abstract class.
        private static bool BindsOwnProperties(INamedTypeSymbol type) => !type.IsAbstract;

        // ConfigurationBinder.Get<T> binds a new point and returns its value; Bind<T> binds the instance it is given as
        // a read-only point.
        private void EmitRoot(StringBuilder writer, ITypeSymbol type, bool nonPublic, int index)
        {
            string typeName = Display(type);
            // A root no call that may set BindNonPublicProperties named carries no code for the properties the option
            // binds, so the option fails loudly there rather than leave them unbound.
            string? guard = NonPublicGuard(type, nonPublic, "        ");
            writer.Append("    private static ").Append(typeName).Append(" GetRoot_").Append(index).Append(Parameters).AppendLine(")");
            writer.AppendLine("    {");
            if (guard is not null) writer.AppendLine(guard);
            writer.Append("        ").Append(typeName).AppendLine(" result = default!;");
            EmitMember(writer, type, "configuration", new Point(null, value => "result = " + value + ";"), parentCollection: false, "        ");
            writer.AppendLine("        return result;");
            writer.AppendLine("    }");
            writer.Append("    private static void BindRoot_").Append(index).Append(Parameters).Append(", ").Append(typeName).AppendLine(" instance)");
            writer.AppendLine("    {");
            if (guard is not null) writer.AppendLine(guard);
            if (type is INamedTypeSymbol { TypeKind: TypeKind.Interface } collection && KindOf(type) is Kind.Dictionary or Kind.Set or Kind.Collection)
            {
                EmitCollectionRoot(writer, collection);
            }
            else
            {
                EmitMember(writer, type, "configuration", new Point("instance", null), parentCollection: false, "        ");
            }
            writer.AppendLine("    }");
        }

        // A root whose object no call that may set BindNonPublicProperties reached carries no code for the properties the
        // option binds, so the option fails loudly there rather than leave them unbound. An object such a call reached
        // carries that code, and so does every type it reaches.
        private string? NonPublicGuard(ITypeSymbol type, bool nonPublic, string indent) =>
            !nonPublic && ReachedObject(type) is { } reached && !_nonPublic.Contains(Identity(reached)) && _optionSensitive.Contains(Identity(reached))
                ? indent + "if (options.BindNonPublicProperties) throw " + Binder + "NonPublicPropertiesNotGenerated(typeof(" + Display(type) + "));"
                : null;

        // Upstream's Get(Type) for each type a non-generic Get names (any root, when one names a type the generator
        // cannot see): the value its binding point holds after binding, null when binding set none, so a value type is
        // returned through its own method that boxes it.
        private void EmitGetByType(StringBuilder writer)
        {
            var boxed = new List<int>();
            writer.Append("    private static bool GetByType").Append(Parameters).AppendLine(", global::System.Type type, out object? value)");
            writer.AppendLine("    {");
            for (int index = 0; index < _roots.Count; index++)
            {
                if (!_roots[index].GetsByType && !_unseen.Get) continue;
                ITypeSymbol type = _roots[index].Type;
                if (type.IsValueType) boxed.Add(index);
                writer.Append("        if (type == typeof(").Append(Display(type)).Append(")) { value = ").Append(type.IsValueType ? "GetObject_" : "GetRoot_")
                    .Append(index).AppendLine("(configuration, options); return true; }");
            }
            writer.AppendLine("        value = null;");
            writer.AppendLine("        return false;");
            writer.AppendLine("    }");
            foreach (int index in boxed)
            {
                ITypeSymbol type = _roots[index].Type;
                writer.Append("    private static object? GetObject_").Append(index).Append(Parameters).AppendLine(")");
                writer.AppendLine("    {");
                if (NonPublicGuard(type, _roots[index].NonPublic, "        ") is { } guard) writer.AppendLine(guard);
                writer.AppendLine("        object? result = null;");
                EmitMember(writer, type, "configuration", new Point(null, value => "result = " + value + ";"), parentCollection: false, "        ");
                writer.AppendLine("        return result;");
                writer.AppendLine("    }");
            }
        }

        // Upstream's Bind(object) binds the instance as its run-time type, the instance its read-only binding point: each
        // type a non-generic Bind names (any root, when one names a type the generator cannot see) by its exact type
        // first, a struct in its box; then each class that is not sealed and each interface, whose root binds the
        // run-time type; then, when a Bind names a type the generator cannot see, any type the program binds.
        private void EmitBindByType(StringBuilder writer)
        {
            writer.Append("    private static bool BindByType").Append(Parameters).AppendLine(", object instance)");
            writer.AppendLine("    {");
            writer.AppendLine("        global::System.Type type = instance.GetType();");
            var exact = new HashSet<string>();
            for (int index = 0; index < _roots.Count; index++)
            {
                if (!_roots[index].BindsByType && !_unseen.Bind) continue;
                ITypeSymbol root = _roots[index].Type;
                ITypeSymbol type = IsNullable(root) ? ((INamedTypeSymbol)root).TypeArguments[0] : root;
                if (type.SpecialType == SpecialType.System_Object || type.IsAbstract || !exact.Add(Identity(type))) continue;
                string typeName = Display(type);
                writer.Append("        if (type == typeof(").Append(typeName).AppendLine("))");
                writer.AppendLine("        {");
                if (type.IsValueType && KindOf(type) == Kind.Object)
                {
                    if (NonPublicGuard(type, _roots[index].NonPublic, "            ") is { } guard) writer.AppendLine(guard);
                    writer.AppendLine("            if (" + Binder + "HasChildren(configuration, options, type))");
                    writer.Append("                Apply_").Append(_ids[Identity(type)])
                        .Append("(configuration, options, ref global::System.Runtime.CompilerServices.Unsafe.Unbox<").Append(typeName).AppendLine(">(instance));");
                }
                else
                {
                    writer.Append("            BindRoot_").Append(index).Append("(configuration, options, (").Append(typeName).AppendLine(")instance);");
                }
                writer.AppendLine("            return true;");
                writer.AppendLine("        }");
            }
            for (int index = 0; index < _roots.Count; index++)
            {
                if (!_roots[index].BindsByType && !_unseen.Bind) continue;
                if (_roots[index].Type is not INamedTypeSymbol { TypeKind: TypeKind.Interface or TypeKind.Class, IsSealed: false, SpecialType: not SpecialType.System_Object } type)
                    continue;
                string held = Fresh("held");
                writer.Append("        if (instance is ").Append(Display(type)).Append(' ').Append(held).Append(") { BindRoot_").Append(index)
                    .Append("(configuration, options, ").Append(held).AppendLine("); return true; }");
            }
            if (_unseen.Bind)
            {
                _bindsAny = true;
                writer.AppendLine("        return TryBindAny(configuration, options, instance, root: true);");
            }
            else
            {
                writer.AppendLine("        return false;");
            }
            writer.AppendLine("    }");
        }

        // Upstream's GetValue(Type) for the types a non-generic GetValue names that only generated code converts.
        private void EmitConvertByType(StringBuilder writer)
        {
            writer.AppendLine("    private static bool ConvertByType(global::System.Type type, string value, string? path, out object? result)");
            writer.AppendLine("    {");
            foreach (ITypeSymbol type in _typeValues)
            {
                writer.Append("        if (type == typeof(").Append(Display(type)).Append(")) { result = ").Append(Convert(type)).AppendLine("; return true; }");
            }
            writer.AppendLine("        result = null;");
            writer.AppendLine("        return false;");
            writer.AppendLine("    }");
        }

        // A value's conversion from the string value at path; null for a type no converter reads, as upstream's
        // TryConvertValue leaves it.
        private string Convert(ITypeSymbol type) => IsUnconvertible(type) ? "null" : Parse(type, "value", "path");

        // Upstream's Bind binds an instance as its run-time type, so a collection interface the program names binds the
        // collection it holds: an array not at all, a dictionary through IDictionary<TKey, TValue>, another collection
        // through ICollection<T>, and anything else by its properties.
        private void EmitCollectionRoot(StringBuilder writer, INamedTypeSymbol type)
        {
            (ITypeSymbol Key, ITypeSymbol Value)? entries = DictionaryTypes(type);
            ITypeSymbol? element = entries is null ? SetElement(type) ?? CollectionElement(type) : null;
            if (element is INamedTypeSymbol { Name: "KeyValuePair", TypeArguments.Length: 2 } pair &&
                pair.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic")
            {
                entries = (pair.TypeArguments[0], pair.TypeArguments[1]);
            }
            writer.AppendLine("        if (" + Binder + "HasChildren(configuration, options, instance.GetType()))");
            writer.AppendLine("        {");
            writer.AppendLine("            if (instance is global::System.Array)");
            writer.AppendLine("            {");
            writer.AppendLine("            }");
            if (entries is { } types)
            {
                string map = Fresh("map");
                writer.Append("            else if (instance is global::System.Collections.Generic.IDictionary<").Append(Display(types.Key)).Append(", ")
                    .Append(Display(types.Value)).Append("> ").Append(map).AppendLine(")");
                writer.AppendLine("            {");
                if (IsBindableKey(types.Key)) EmitEntries(writer, types.Key, types.Value, map, "configuration", "                ");
                writer.AppendLine("            }");
            }
            if (element is not null)
            {
                string items = Fresh("items");
                writer.Append("            else if (instance is global::System.Collections.Generic.ICollection<").Append(Display(element)).Append("> ")
                    .Append(items).AppendLine(")");
                writer.AppendLine("            {");
                EmitItems(writer, element, "configuration", item => items + ".Add(" + item + ");", "                ");
                writer.AppendLine("            }");
            }
            _bindsAny = true;
            writer.Append("            else BindAny(configuration, options, instance, typeof(").Append(Display(type)).AppendLine("));");
            writer.AppendLine("        }");
        }

        // The object type a type binds through: itself, a nullable's struct, a converted class or struct, or the
        // element or value type of a collection or dictionary of one.
        private static INamedTypeSymbol? ReachedObject(ITypeSymbol type) => KindOf(type) switch
        {
            Kind.Object => ObjectOf(type),
            Kind.Value => ConvertedObjectOf(type),
            Kind.Dictionary => ReachedObject(DictionaryTypes(type)!.Value.Value),
            Kind.Set => ReachedObject(SetElement(type)!),
            Kind.Collection => ReachedObject(CollectionElement(type)!),
            _ => null,
        };

        // The object types whose binding BindNonPublicProperties changes: those with a property it binds or makes
        // writable, and those whose public properties or constructor parameters reach one. One walk over the reverse
        // edges, linear in the types and their properties.
        private HashSet<string> OptionSensitiveObjects()
        {
            var sensitive = new HashSet<string>();
            var reachedFrom = new Dictionary<string, List<string>>();
            var pending = new Queue<string>();
            foreach (INamedTypeSymbol objectType in _objects)
            {
                string identity = Identity(objectType);
                // A class or interface reaches the types its instances can have; a type of its own, its properties and
                // constructor parameters.
                var children = new List<INamedTypeSymbol>();
                if (_dispatch.TryGetValue(identity, out IReadOnlyList<INamedTypeSymbol>? derived)) children.AddRange(derived);
                if (BindsOwnProperties(objectType))
                {
                    var reached = new List<ITypeSymbol>();
                    foreach (BoundProperty property in BindableProperties(objectType, _assembly))
                    {
                        if (property.Ignored) continue;
                        if ((!property.PublicGetter || property.Setter is not null && !property.PublicSetter) && sensitive.Add(identity))
                            pending.Enqueue(identity);
                        if (property.PublicGetter) reached.Add(property.Property.Type);
                    }
                    if (BindingConstructor(objectType) is { } constructor) reached.AddRange(constructor.Parameters.Select(parameter => parameter.Type));
                    foreach (ITypeSymbol type in reached)
                    {
                        if (ReachedObject(type) is { } child) children.Add(child);
                    }
                }
                foreach (INamedTypeSymbol child in children)
                {
                    string childIdentity = Identity(child);
                    if (!reachedFrom.TryGetValue(childIdentity, out List<string>? parents)) reachedFrom.Add(childIdentity, parents = new List<string>());
                    parents.Add(identity);
                }
            }
            while (pending.Count > 0)
            {
                if (!reachedFrom.TryGetValue(pending.Dequeue(), out List<string>? parents)) continue;
                foreach (string parent in parents)
                {
                    if (sensitive.Add(parent)) pending.Enqueue(parent);
                }
            }
            return sensitive;
        }

        // Upstream's CreateInstance: a type with a public parameterless constructor is created with it, a struct as
        // Activator creates it; one public constructor with parameters is called with each parameter bound from the
        // section of its name.
        private static IMethodSymbol? BindingConstructor(INamedTypeSymbol type)
        {
            if (type.IsAbstract || type.IsValueType) return null;
            IMethodSymbol[] constructors = PublicConstructors(type);
            return constructors.Length == 1 && constructors[0].Parameters.Length > 0 ? constructors[0] : null;
        }

        private static IMethodSymbol[] PublicConstructors(INamedTypeSymbol type) =>
            type.InstanceConstructors.Where(constructor => constructor.DeclaredAccessibility == Accessibility.Public).ToArray();

        private void EmitObject(StringBuilder writer, INamedTypeSymbol type)
        {
            int id = _ids[Identity(type)];
            string typeName = Display(type);
            writer.Append("    private static ").Append(typeName).Append(" Bind_").Append(id).Append(Parameters).AppendLine(")");
            writer.AppendLine("    {");
            IMethodSymbol? bindingConstructor = EmitCreation(writer, type, id, bind: true);
            writer.AppendLine("    }");
            if (_dispatch.TryGetValue(Identity(type), out IReadOnlyList<INamedTypeSymbol>? derived)) EmitDispatch(writer, type, id, derived);
            if (!BindsOwnProperties(type)) return;

            var constructorNames = new HashSet<string>(
                bindingConstructor?.Parameters.Select(parameter => parameter.Name) ?? Enumerable.Empty<string>(),
                System.StringComparer.OrdinalIgnoreCase);
            string target = (type.IsValueType ? "ref " : "") + typeName + " result";
            if (bindingConstructor is not null)
            {
                writer.Append("    private static void Apply_").Append(id).Append(Parameters).Append(", ").Append(target)
                    .Append(") => Apply_").Append(id).AppendLine("(configuration, options, result, false);");
            }
            writer.Append("    private static void Apply_").Append(id).Append(Parameters).Append(", ").Append(target)
                .Append(bindingConstructor is null ? "" : ", bool constructed").AppendLine(")");
            writer.AppendLine("    {");
            // Upstream's BindProperties: with ErrorOnUnknownConfiguration, a child no property of the instance's type is
            // named after (any property, matched ignoring case) fails.
            writer.AppendLine("        if (options.ErrorOnUnknownConfiguration)");
            writer.Append("            " + Binder + "ThrowOnUnknownConfiguration(configuration, typeof(").Append(typeName).Append("), ")
                .Append(KeysOf(type)).AppendLine(");");
            bool nonPublic = _nonPublic.Contains(Identity(type));
            foreach (BoundProperty property in BindableProperties(type, _assembly))
            {
                EmitProperty(writer, type, property, nonPublic, bindingConstructor is null ? null : constructorNames);
            }
            writer.AppendLine("    }");
        }

        // Dispatch_N: upstream's BindProperties binds the properties of instance.GetType(), so an instance held where a
        // class that is not sealed or an interface binds is bound by its run-time type's Apply_N (a struct in its box).
        // A type the generator did not see, or cannot name, fails rather than bind as another type.
        private void EmitDispatch(StringBuilder writer, INamedTypeSymbol type, int id, IReadOnlyList<INamedTypeSymbol> derived)
        {
            string typeName = Display(type);
            writer.Append("    private static void Dispatch_").Append(id).Append(Parameters).Append(", ").Append(typeName).AppendLine(" result)");
            writer.AppendLine("    {");
            writer.AppendLine("        global::System.Type type = result.GetType();");
            string keyword = "if";
            if (BindsOwnProperties(type))
            {
                writer.Append("        if (type == typeof(").Append(typeName).Append(")) Apply_").Append(id).AppendLine("(configuration, options, result);");
                keyword = "else if";
            }
            foreach (INamedTypeSymbol candidate in derived)
            {
                string candidateName = Display(candidate);
                int candidateId = _ids[Identity(candidate)];
                writer.Append("        ").Append(keyword).Append(" (type == typeof(").Append(candidateName).Append(")) Apply_").Append(candidateId)
                    .Append("(configuration, options, ")
                    .Append(candidate.IsValueType
                        ? "ref global::System.Runtime.CompilerServices.Unsafe.Unbox<" + candidateName + ">(result)"
                        : "(" + candidateName + ")result")
                    .AppendLine(");");
                keyword = "else if";
            }
            writer.Append("        ").Append(keyword == "if" ? "" : "else ").Append("throw " + Binder + "UnseenType(type, typeof(").Append(typeName).AppendLine("));");
            writer.AppendLine("    }");
        }

        // BindAny: an instance held where object binds, or where an interface collection holds what is not one, is bound
        // by its run-time type, as upstream's BindProperties binds it: object itself has no properties, and any other
        // type is one whose properties generated code binds, or it fails. At a root (Bind(object)), a section without
        // children binds nothing, as upstream's BindInstance leaves it.
        private void EmitBindAny(StringBuilder writer)
        {
            writer.Append("    private static bool TryBindAny").Append(Parameters).AppendLine(", object result, bool root)");
            writer.AppendLine("    {");
            writer.AppendLine("        global::System.Type type = result.GetType();");
            writer.AppendLine("        if (type == typeof(object))");
            writer.AppendLine("        {");
            writer.AppendLine("            if ((!root || " + Binder + "HasChildren(configuration, options, type)) && options.ErrorOnUnknownConfiguration)");
            writer.AppendLine("                " + Binder + "ThrowOnUnknownConfiguration(configuration, type, null);");
            writer.AppendLine("        }");
            foreach (INamedTypeSymbol objectType in _objects)
            {
                if (!BindsOwnProperties(objectType)) continue;
                string typeName = Display(objectType);
                writer.Append("        else if (type == typeof(").Append(typeName).AppendLine("))");
                writer.AppendLine("        {");
                writer.AppendLine("            if (!root || " + Binder + "HasChildren(configuration, options, type))");
                writer.Append("                Apply_").Append(_ids[Identity(objectType)]).Append("(configuration, options, ")
                    .Append(objectType.IsValueType
                        ? "ref global::System.Runtime.CompilerServices.Unsafe.Unbox<" + typeName + ">(result)"
                        : "(" + typeName + ")result")
                    .AppendLine(");");
                writer.AppendLine("        }");
            }
            writer.AppendLine("        else");
            writer.AppendLine("        {");
            writer.AppendLine("            return false;");
            writer.AppendLine("        }");
            writer.AppendLine("        return true;");
            writer.AppendLine("    }");
            writer.Append("    private static void BindAny").Append(Parameters).AppendLine(", object result, global::System.Type bound)");
            writer.AppendLine("    {");
            writer.AppendLine("        if (!TryBindAny(configuration, options, result, root: false)) throw " + Binder + "UnseenType(result.GetType(), bound);");
            writer.AppendLine("    }");
        }

        // Upstream's CreateInstance as the statements of a method returning the instance: an abstract type or interface,
        // a class without a public constructor or with several taking parameters fails; a struct is created as
        // Activator creates it; one public constructor taking parameters is called with each bound from its section;
        // otherwise the parameterless one. Binding an object's properties (Apply_N) follows when bind is set. Returns
        // the constructor whose parameters bind.
        private IMethodSymbol? EmitCreation(StringBuilder writer, INamedTypeSymbol type, int id, bool bind)
        {
            string typeName = Display(type);
            IMethodSymbol[] constructors = PublicConstructors(type);
            bool hasParameterless = constructors.Any(constructor => constructor.Parameters.Length == 0);
            if (type.IsAbstract)
            {
                writer.Append("        throw " + Binder + "CannotActivateAbstractOrInterface(typeof(").Append(typeName).AppendLine("));");
            }
            else if (type.IsValueType)
            {
                writer.Append("        var result = ").Append(CreateStruct(type)).AppendLine(";");
                if (bind) writer.Append("        Apply_").Append(id).AppendLine("(configuration, options, ref result);");
                writer.AppendLine("        return result;");
            }
            else if (constructors.Length == 0)
            {
                writer.Append("        throw " + Binder + "MissingPublicInstanceConstructor(typeof(").Append(typeName).AppendLine("));");
            }
            else if (constructors.Length > 1 && !hasParameterless)
            {
                writer.Append("        throw " + Binder + "MultipleParameterizedConstructors(typeof(").Append(typeName).AppendLine("));");
            }
            else if (!hasParameterless)
            {
                EmitConstructorBinding(writer, type, id, constructors[0], bind);
                return constructors[0];
            }
            else
            {
                IMethodSymbol parameterless = constructors.First(constructor => constructor.Parameters.Length == 0);
                writer.Append("        var result = ").Append(Construct(type, parameterless, System.Array.Empty<string>())).AppendLine(";");
                if (bind) writer.Append("        Apply_").Append(id).AppendLine("(configuration, options, result);");
                writer.AppendLine("        return result;");
            }
            return null;
        }

        // Create_N: a collection class as upstream's CreateInstance creates it, its items bound after.
        private void EmitCreate(StringBuilder writer, INamedTypeSymbol type)
        {
            int id = _collectionIds[Identity(type)];
            writer.Append("    private static ").Append(Display(type)).Append(" Create_").Append(id).Append(Parameters).AppendLine(")");
            writer.AppendLine("    {");
            EmitCreation(writer, type, id, bind: false);
            writer.AppendLine("    }");
        }

        // Upstream's BindProperty: a property binds when its getter is public, or any getter under
        // BindNonPublicProperties; it is read-only without a setter, or with a non-public one unless that option is set.
        // A property a constructor parameter bound keeps its value, its setter called with it (ResetPropertyValue).
        private void EmitProperty(StringBuilder writer, INamedTypeSymbol owner, BoundProperty property, bool nonPublic, HashSet<string>? constructorNames)
        {
            if (property.Ignored || !property.PublicGetter && !nonPublic) return;
            if (property.PublicGetter && (property.PublicSetter || property.Setter is null || !nonPublic))
            {
                EmitPropertyPoint(writer, owner, property, property.PublicSetter, constructorNames, "        ");
                return;
            }
            writer.AppendLine("        if (options.BindNonPublicProperties)");
            writer.AppendLine("        {");
            EmitPropertyPoint(writer, owner, property, property.Setter is not null, constructorNames, "            ");
            writer.AppendLine("        }");
            if (property.PublicGetter)
            {
                writer.AppendLine("        else");
                writer.AppendLine("        {");
                EmitPropertyPoint(writer, owner, property, settable: false, constructorNames, "            ");
                writer.AppendLine("        }");
            }
        }

        private void EmitPropertyPoint(
            StringBuilder writer, INamedTypeSymbol owner, BoundProperty property, bool settable, HashSet<string>? constructorNames, string indent)
        {
            string getter = Getter(owner, property);
            System.Func<string, string>? set = settable ? value => Setter(owner, property, value) : null;
            string section = "configuration.GetSection(\"" + Escape(PropertyKey(property.Property)) + "\")";
            var point = new Point(getter, set, keepsCurrent: settable && property.SetterObservable);
            if (constructorNames is not null && constructorNames.Contains(property.Name))
            {
                writer.Append(indent).AppendLine("if (constructed)");
                writer.Append(indent).AppendLine("{");
                if (set is not null && property.SetterObservable) writer.Append(indent).Append("    ").AppendLine(set(getter));
                writer.Append(indent).AppendLine("}");
                writer.Append(indent).AppendLine("else");
                writer.Append(indent).AppendLine("{");
                EmitMember(writer, property.Property.Type, section, point, parentCollection: false, indent + "    ");
                writer.Append(indent).AppendLine("}");
                return;
            }
            EmitMember(writer, property.Property.Type, section, point, parentCollection: false, indent);
        }

        private string Getter(INamedTypeSymbol owner, BoundProperty property)
        {
            if (property.DirectGetter) return Member(owner, property);
            string name = AccessorFor(property, property.Getter, Display(property.Property.Type), setter: false);
            return name + "(" + Receiver(owner, property) + ")";
        }

        private string Setter(INamedTypeSymbol owner, BoundProperty property, string value)
        {
            if (property.DirectSetter) return Member(owner, property) + " = " + value + ";";
            string name = AccessorFor(property, property.Setter!, "void", setter: true);
            return name + "(" + Receiver(owner, property) + ", " + value + ");";
        }

        // The property as code names it: through its declaring type, where a property a derived type declares under
        // the same name would hide it.
        private static string Member(INamedTypeSymbol owner, BoundProperty property)
        {
            INamedTypeSymbol declaring = property.Property.ContainingType;
            if (property.IsStatic) return Display(declaring) + "." + Identifier(property.Name);
            string receiver = SymbolEqualityComparer.Default.Equals(declaring, owner) ? "result" : "((" + Display(declaring) + ")result)";
            return receiver + "." + Identifier(property.Name);
        }

        private static string Receiver(INamedTypeSymbol owner, BoundProperty property) =>
            property.IsStatic ? "default" : owner.IsValueType ? "ref result" : "result";

        // An UnsafeAccessor calling a getter or setter generated code cannot name, as reflection calls it, by its
        // metadata name (an explicit interface implementation's names its interface). A static accessor's target
        // only names the type that declares it.
        private string AccessorFor(BoundProperty property, IMethodSymbol accessor, string returnType, bool setter)
        {
            INamedTypeSymbol declaring = accessor.ContainingType;
            string key = Identity(declaring) + "::" + accessor.MetadataName;
            if (_accessorNames.TryGetValue(key, out string? name)) return name;
            name = (setter ? "Set_" : "Get_") + _accessorNames.Count;
            _accessorNames.Add(key, name);
            string kind = property.IsStatic ? "StaticMethod" : "Method";
            _accessors.Append("    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.")
                .Append(kind).Append(", Name = \"").Append(Escape(accessor.MetadataName)).AppendLine("\")]");
            _accessors.Append("    private static extern ").Append(returnType).Append(' ').Append(name).Append('(')
                .Append(declaring.IsValueType && !property.IsStatic ? "ref " : "").Append(Display(declaring)).Append(" target")
                .AppendLine(setter ? ", " + Display(property.Property.Type) + " value);" : ");");
            return name;
        }

        private void EmitConstructorBinding(StringBuilder writer, INamedTypeSymbol type, int id, IMethodSymbol constructor, bool bind)
        {
            string typeName = Display(type);
            if (constructor.Parameters.FirstOrDefault(parameter => parameter.RefKind != RefKind.None) is { } byReference)
            {
                writer.Append("        throw " + Binder + "CannotBindToConstructorParameter(typeof(").Append(typeName).Append("), \"")
                    .Append(Escape(byReference.Name)).AppendLine("\");");
                return;
            }
            var names = new HashSet<string>(ConstructorPropertyNames(type), System.StringComparer.OrdinalIgnoreCase);
            string[] unmatched = constructor.Parameters.Where(parameter => !names.Contains(parameter.Name)).Select(parameter => parameter.Name).ToArray();
            if (unmatched.Length > 0)
            {
                writer.Append("        throw " + Binder + "ConstructorParametersDoNotMatchProperties(typeof(").Append(typeName).Append("), \"")
                    .Append(Escape(string.Join(",", unmatched))).AppendLine("\");");
                return;
            }

            var arguments = new List<string>();
            for (int index = 0; index < constructor.Parameters.Length; index++)
            {
                IParameterSymbol parameter = constructor.Parameters[index];
                string argument = "argument_" + id + "_" + index;
                string bound = "bound_" + id + "_" + index;
                arguments.Add(argument);
                writer.Append("        ").Append(Display(parameter.Type)).Append(' ').Append(argument).AppendLine(" = default!;");
                writer.Append("        bool ").Append(bound).AppendLine(" = false;");
                EmitMember(writer, parameter.Type, "configuration.GetSection(\"" + Escape(parameter.Name) + "\")",
                    new Point(null, value => argument + " = " + value + "; " + bound + " = true;"), parentCollection: false, "        ");
                // Upstream's BindParameter: a parameter its section leaves null takes its default value, or fails.
                bool nullable = parameter.Type.IsReferenceType || IsNullable(parameter.Type);
                writer.Append("        if (!").Append(bound).Append(nullable ? " || " + argument + " is null" : "").AppendLine(")");
                writer.AppendLine("        {");
                string? defaultValue = DefaultValue(parameter);
                if (defaultValue is null)
                {
                    writer.Append("            throw " + Binder + "ParameterHasNoMatchingConfig(typeof(").Append(typeName).Append("), \"")
                        .Append(Escape(parameter.Name)).AppendLine("\");");
                }
                else
                {
                    writer.Append("            ").Append(argument).Append(" = ").Append(defaultValue).AppendLine(";");
                }
                writer.AppendLine("        }");
            }
            writer.Append("        var result = ").Append(Construct(type, constructor, arguments)).AppendLine(";");
            if (bind) writer.Append("        Apply_").Append(id).AppendLine("(configuration, options, result, true);");
            writer.AppendLine("        return result;");
        }

        // A constructor call; one that leaves required members unset goes through an accessor, as reflection ignores them.
        private string Construct(INamedTypeSymbol type, IMethodSymbol constructor, IReadOnlyList<string> arguments)
        {
            if (!SetsRequiredMembersOf(type, constructor)) return "new " + Display(type) + "(" + string.Join(", ", arguments) + ")";
            string key = Identity(type) + "::" + constructor.ToDisplayString();
            if (!_accessorNames.TryGetValue(key, out string? name))
            {
                name = "Construct_" + _accessorNames.Count;
                _accessorNames.Add(key, name);
                _accessors.AppendLine("    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Constructor)]");
                _accessors.Append("    private static extern ").Append(Display(type)).Append(' ').Append(name).Append('(')
                    .Append(string.Join(", ", constructor.Parameters.Select((parameter, index) => Display(parameter.Type) + " value" + index)))
                    .AppendLine(");");
            }
            return name + "(" + string.Join(", ", arguments) + ")";
        }

        private static bool SetsRequiredMembersOf(INamedTypeSymbol type, IMethodSymbol constructor) =>
            DeclaringTypes(type).SelectMany(declaring => declaring.GetMembers())
                .Any(member => member is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true }) &&
            !constructor.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute");

        // A struct as Activator creates one: through its public parameterless constructor when it declares one, else
        // its default value.
        private string CreateStruct(INamedTypeSymbol type)
        {
            IMethodSymbol? parameterless = type.InstanceConstructors.FirstOrDefault(constructor =>
                constructor.Parameters.Length == 0 && !constructor.IsImplicitlyDeclared && constructor.DeclaredAccessibility == Accessibility.Public);
            return parameterless is null ? "default(" + Display(type) + ")" : Construct(type, parameterless, System.Array.Empty<string>());
        }

        // One binding point bound from its section, as upstream's BindInstance binds it.
        private void EmitMember(StringBuilder writer, ITypeSymbol type, string sectionExpression, Point point, bool parentCollection, string indent)
        {
            string section = Fresh("section");
            writer.Append(indent).Append(ConfigurationType).Append(' ').Append(section).Append(" = ").Append(sectionExpression).AppendLine(";");
            string? assigned = null;
            Point inner = point;
            if (point.KeepsCurrent && point.Current is not null && point.Set is not null)
            {
                assigned = Fresh("assigned");
                writer.Append(indent).Append("bool ").Append(assigned).AppendLine(" = false;");
                System.Func<string, string> set = point.Set;
                inner = new Point(point.Current, value => set(value) + " " + assigned + " = true;");
            }
            switch (KindOf(type))
            {
                case Kind.Value when ConvertedObjectOf(type) is not null:
                    EmitConvertedObject(writer, type, section, inner, parentCollection, indent);
                    break;
                case Kind.Value:
                    EmitValue(writer, type, section, inner, indent);
                    break;
                case Kind.Section:
                    // Upstream's BindInstance hands an IConfigurationSection the section itself.
                    if (inner.Set is not null) writer.Append(indent).AppendLine(inner.Set("(" + SectionType + ")" + section));
                    break;
                case Kind.Object:
                    EmitObjectMember(writer, type, section, inner, parentCollection, indent);
                    break;
                case Kind.Dictionary:
                    EmitDictionary(writer, type, section, inner, parentCollection, indent);
                    break;
                case Kind.Set:
                    EmitSet(writer, type, section, inner, parentCollection, indent);
                    break;
                case Kind.Collection:
                    EmitCollection(writer, type, section, inner, parentCollection, indent);
                    break;
                default:
                    writer.Append(indent).Append("// ").Append(Name(type)).AppendLine(": binding leaves this type alone.");
                    break;
            }
            if (assigned is not null)
            {
                string keep = Fresh("keep");
                writer.Append(indent).Append("if (!").Append(assigned).Append(" && ").Append(point.Current).Append(" is { } ").Append(keep).Append(") ")
                    .AppendLine(point.Set!(keep));
            }
        }

        // A value its TypeConverter converts. Without a value, a section with children takes upstream's object path,
        // which ReadValue follows: an instance is created when the point holds none, and the children are checked
        // against the type's properties. An object point binds the instance it holds by its run-time type (BindAny).
        private void EmitValue(StringBuilder writer, ITypeSymbol type, string section, Point point, string indent)
        {
            string value = Fresh("value");
            string path = Fresh("path");
            string parsed = Fresh("parsed");
            bool nullable = IsNullable(type);
            ITypeSymbol underlying = nullable ? ((INamedTypeSymbol)type).TypeArguments[0] : type;
            string underlyingName = Display(underlying);
            string keys = KeysOf(underlying as INamedTypeSymbol);
            string? created = null;
            string activation = "0";
            string? held = null;
            if (underlying.SpecialType == SpecialType.System_Object && point.Current is not null)
            {
                held = Fresh("held");
                writer.Append(indent).Append("object? ").Append(held).Append(" = ").Append(point.Current).AppendLine(";");
                point = new Point(held, point.Set, point.KeepsCurrent);
            }
            string held6 = held is null ? "0" : "6";
            if (point.Set is null)
            {
                // A read-only point that holds no instance is left alone, unchecked.
                if (point.Current is not null && (!type.IsValueType || nullable)) activation = "(" + point.Current + " is null ? 5 : " + held6 + ")";
            }
            else
            {
                int code = Activation(underlying, out created);
                // A value type's point always holds a value, except a new one.
                if (type.IsValueType && !nullable && point.Current is not null) code = 0;
                if (code != 0)
                {
                    activation = point.Current is null
                        ? code.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        : "(" + point.Current + " is null ? " + code.ToString(System.Globalization.CultureInfo.InvariantCulture) + " : " + held6 + ")";
                }
                if (code != 1) created = null;
            }
            string call = Binder + "ReadValue(" + section + ", options, typeof(" + underlyingName + "), " + keys + ", " + activation +
                ", out string? " + value + ", out string? " + path + ")";
            string? state = created is null && held is null ? null : Fresh("state");
            if (state is null)
            {
                writer.Append(indent).Append("if (").Append(call).AppendLine(" == 1)");
            }
            else
            {
                writer.Append(indent).Append("int ").Append(state).Append(" = ").Append(call).AppendLine(";");
                writer.Append(indent).Append("if (").Append(state).AppendLine(" == 1)");
            }
            writer.Append(indent).AppendLine("{");
            writer.Append(indent).Append("    ").Append(Display(type)).Append(' ').Append(parsed).Append(" = ").Append(value)
                .Append(" is null ? default! : ").Append(Parse(type, value, path + "!")).AppendLine(";");
            writer.Append(indent).Append("    ").AppendLine(point.Set is null ? "_ = " + parsed + ";" : point.Set(parsed));
            writer.Append(indent).AppendLine("}");
            if (created is not null)
            {
                writer.Append(indent).Append("else if (").Append(state).AppendLine(" == 2)");
                writer.Append(indent).AppendLine("{");
                writer.Append(indent).Append("    ").AppendLine(point.Set!(created!));
                writer.Append(indent).Append("    if (options.ErrorOnUnknownConfiguration) " + Binder + "ThrowOnUnknownConfiguration(").Append(section)
                    .Append(", typeof(").Append(underlyingName).Append("), ").Append(keys).AppendLine(");");
                writer.Append(indent).AppendLine("}");
            }
            if (held is not null)
            {
                _bindsAny = true;
                writer.Append(indent).Append("else if (").Append(state).Append(" == 3) BindAny(").Append(section).Append(", options, ").Append(held)
                    .AppendLine("!, typeof(object));");
            }
        }

        // A class or struct its [TypeConverter] converts from the section's value, as upstream's TryConvertValue
        // converts it: not at all when the converter cannot convert from a string, and a nullable's empty value is
        // null. Otherwise the section binds as any other object.
        private void EmitConvertedObject(StringBuilder writer, ITypeSymbol type, string section, Point point, bool parentCollection, string indent)
        {
            INamedTypeSymbol objectType = ConvertedObjectOf(type)!;
            string value = Fresh("value");
            string path = Fresh("path");
            string parsed = Fresh("parsed");
            string converted = Fresh("converted");
            string temporary = Fresh("temporary");
            writer.Append(indent).Append(Display(type)).Append(' ').Append(parsed).AppendLine(" = default!;");
            writer.Append(indent).Append("bool ").Append(converted).AppendLine(" = false;");
            writer.Append(indent).Append("if (" + Binder + "ValueIsPresent(").Append(section).Append(", out string? ").Append(value)
                .Append(", out string? ").Append(path).AppendLine("))");
            writer.Append(indent).AppendLine("{");
            writer.Append(indent).Append("    if (").Append(value).Append(" is null").Append(IsNullable(type) ? " || " + value + ".Length == 0" : "")
                .Append(") ").Append(converted).AppendLine(" = true;");
            writer.Append(indent).Append("    else if (" + Binder + "TryParseWithConverter<").Append(Display(objectType)).Append(">(")
                .Append(NewConverter(ConverterOf(objectType)!, objectType)).Append(", ").Append(value).Append(", ").Append(path)
                .Append(", out ").Append(Display(objectType)).Append(' ').Append(temporary).AppendLine("))");
            writer.Append(indent).AppendLine("    {");
            writer.Append(indent).Append("        ").Append(parsed).Append(" = ").Append(temporary).AppendLine(";");
            writer.Append(indent).Append("        ").Append(converted).AppendLine(" = true;");
            writer.Append(indent).AppendLine("    }");
            writer.Append(indent).AppendLine("}");
            writer.Append(indent).Append("if (").Append(converted).AppendLine(")");
            writer.Append(indent).AppendLine("{");
            writer.Append(indent).Append("    ").AppendLine(point.Set is null ? "_ = " + parsed + ";" : point.Set(parsed));
            writer.Append(indent).AppendLine("}");
            writer.Append(indent).AppendLine("else");
            writer.Append(indent).AppendLine("{");
            EmitObjectMember(writer, type, section, point, parentCollection, indent + "    ");
            writer.Append(indent).AppendLine("}");
        }

        // Upstream's CreateInstance for a type TypeDescriptor converts intrinsically, as ReadValue's activation: 1 when
        // generated code creates the instance (created), 2 to 4 when CreateInstance fails (an abstract type or
        // interface, no public constructor, several with parameters), 0 when nothing is created. NetWasm: such an
        // instance's own properties are not bound from the children; of these types only CultureInfo has settable
        // ones, its culture data, which NetWasm's own globalization holds.
        private int Activation(ITypeSymbol type, out string? created)
        {
            created = null;
            if (type.IsValueType)
            {
                created = "new " + Display(type) + "()";
                return 1;
            }
            if (type.SpecialType == SpecialType.System_Object)
            {
                created = "new object()";
                return 1;
            }
            if (type is not INamedTypeSymbol named || named.IsAbstract) return 2;
            IMethodSymbol[] constructors = PublicConstructors(named);
            if (constructors.Length == 0) return 3;
            if (constructors.FirstOrDefault(constructor => constructor.Parameters.Length == 0) is { } parameterless)
            {
                created = Construct(named, parameterless, System.Array.Empty<string>());
                return 1;
            }
            return constructors.Length > 1 ? 4 : 0;
        }

        // The names ErrorOnUnknownConfiguration accepts for a type as one literal: a separator no name holds, then the
        // names it separates, so a program carries no array of them.
        private static string KeysOf(INamedTypeSymbol? type)
        {
            string[] keys = type is null ? System.Array.Empty<string>() : PropertyKeys(type).ToArray();
            if (keys.Length == 0) return "null";
            char separator = '\0';
            while (keys.Any(key => key.IndexOf(separator) >= 0)) separator++;
            return SymbolDisplay.FormatLiteral(separator + string.Join(separator.ToString(), keys), quote: true);
        }

        // An object: bound when its section has children, into the instance the point holds or a new one (a struct
        // into a copy that is set back); in a collection, an item with an empty value is a new instance. A nullable
        // struct's empty value is null.
        private void EmitObjectMember(StringBuilder writer, ITypeSymbol type, string section, Point point, bool parentCollection, string indent)
        {
            INamedTypeSymbol objectType = ObjectOf(type)!;
            int id = _ids[Identity(objectType)];
            string create = "Bind_" + id + "(" + section + ", options)";
            bool nullable = IsNullable(type);
            string inner = indent + "    ";
            if (nullable)
            {
                string value = Fresh("value");
                writer.Append(indent).Append("if (" + Binder + "ValueIsPresent(").Append(section).Append(", out string? ").Append(value)
                    .Append(", out _) && string.IsNullOrEmpty(").Append(value).AppendLine("))");
                writer.Append(indent).AppendLine("{");
                if (point.Set is not null) writer.Append(inner).AppendLine(point.Set("null"));
                writer.Append(indent).AppendLine("}");
                writer.Append(indent).Append("else ");
            }
            else
            {
                writer.Append(indent);
            }
            writer.Append("if (" + Binder + "HasChildren(").Append(section).Append(", options, typeof(").Append(Display(type)).AppendLine(")))");
            writer.Append(indent).AppendLine("{");
            if (point.Current is null)
            {
                writer.Append(inner).AppendLine(point.Set!(create));
            }
            else if (!objectType.IsValueType || nullable)
            {
                string existing = Fresh("existing");
                writer.Append(inner).Append("var ").Append(existing).Append(" = ").Append(point.Current).AppendLine(";");
                writer.Append(inner).Append("if (").Append(existing).AppendLine(" is null)");
                writer.Append(inner).AppendLine("{");
                if (point.Set is not null) writer.Append(inner).Append("    ").AppendLine(point.Set(create));
                writer.Append(inner).AppendLine("}");
                writer.Append(inner).AppendLine("else");
                writer.Append(inner).AppendLine("{");
                if (nullable)
                {
                    string copy = Fresh("copy");
                    writer.Append(inner).Append("    var ").Append(copy).Append(" = ").Append(existing).AppendLine(".Value;");
                    writer.Append(inner).Append("    Apply_").Append(id).Append('(').Append(section).Append(", options, ref ").Append(copy).AppendLine(");");
                    if (point.Set is not null) writer.Append(inner).Append("    ").AppendLine(point.Set(copy));
                }
                else
                {
                    writer.Append(inner).Append(_dispatch.ContainsKey(Identity(objectType)) ? "    Dispatch_" : "    Apply_").Append(id).Append('(')
                        .Append(section).Append(", options, ").Append(existing).AppendLine(");");
                }
                writer.Append(inner).AppendLine("}");
            }
            else
            {
                string copy = Fresh("copy");
                writer.Append(inner).Append("var ").Append(copy).Append(" = ").Append(point.Current).AppendLine(";");
                writer.Append(inner).Append("Apply_").Append(id).Append('(').Append(section).Append(", options, ref ").Append(copy).AppendLine(");");
                if (point.Set is not null) writer.Append(inner).AppendLine(point.Set(copy));
            }
            writer.Append(indent).AppendLine("}");
            if (parentCollection && point.Set is not null && (point.Current is null || !objectType.IsValueType || nullable))
            {
                writer.Append(indent).Append("else if (" + Binder + "ValueIsEmpty(").Append(section).Append(')')
                    .Append(point.Current is null ? "" : " && " + point.Current + " is null").AppendLine(")");
                writer.Append(indent).AppendLine("{");
                writer.Append(inner).AppendLine(point.Set(create));
                writer.Append(indent).AppendLine("}");
            }
        }

        // A collection, as upstream binds one from a section with children: an array or a read-only interface becomes
        // a new array after what the point held, and only a writable point takes one; a list, IList<T> or
        // ICollection<T> gets the items added, a new List<T> when the point held none. A byte[] with a value is base64,
        // appended to the bytes the point held. Without children, an empty value is an empty array, or in a
        // collection a new instance.
        private void EmitCollection(StringBuilder writer, ITypeSymbol type, string section, Point point, bool parentCollection, string indent)
        {
            ITypeSymbol element = CollectionElement(type)!;
            string elementName = Display(element);
            string inner = indent + "    ";
            if (Name(type) == "byte[]")
            {
                string value = Fresh("value");
                string path = Fresh("path");
                string bytes = Fresh("bytes");
                writer.Append(indent).Append("if (" + Binder + "ValueIsPresent(").Append(section).Append(", out string? ").Append(value)
                    .Append(", out string? ").Append(path).AppendLine("))");
                writer.Append(indent).AppendLine("{");
                writer.Append(inner).Append("byte[]? ").Append(bytes).Append(" = ").Append(value).Append(" is null ? null : " + Binder + "ParseBase64(")
                    .Append(value).Append(", ").Append(path).AppendLine("!);");
                if (point.Set is not null)
                {
                    if (point.Current is null)
                    {
                        writer.Append(inner).AppendLine(point.Set(bytes + "!"));
                    }
                    else
                    {
                        string previous = Fresh("previous");
                        writer.Append(inner).Append("if (").Append(point.Current).Append(" is { Length: > 0 } ").Append(previous).AppendLine(")");
                        writer.Append(inner).AppendLine("{");
                        writer.Append(inner).Append("    if (").Append(bytes).Append(" is { Length: > 0 }) ")
                            .AppendLine(point.Set(Binder + "ConcatBytes(" + previous + ", " + bytes + ")"));
                        writer.Append(inner).AppendLine("}");
                        writer.Append(inner).Append("else ").AppendLine(point.Set(bytes + "!"));
                    }
                }
                writer.Append(indent).AppendLine("}");
                writer.Append(indent).Append("else ");
            }
            else
            {
                writer.Append(indent);
            }
            writer.Append("if (" + Binder + "HasChildren(").Append(section).Append(", options, typeof(").Append(Display(type)).AppendLine(")))");
            writer.Append(indent).AppendLine("{");
            if (IsAppended(type))
            {
                if (point.Set is not null)
                {
                    string values = Fresh("values");
                    writer.Append(inner).Append("var ").Append(values).Append(" = new " + ListType).Append(elementName).AppendLine(">();");
                    if (point.Current is not null)
                    {
                        string previous = Fresh("previous");
                        writer.Append(inner).Append("if (").Append(point.Current).Append(" is { } ").Append(previous).Append(") ")
                            .Append(values).Append(".AddRange(").Append(previous).AppendLine(");");
                    }
                    EmitItems(writer, element, section, item => values + ".Add(" + item + ");", inner);
                    writer.Append(inner).AppendLine(point.Set(values + ".ToArray()"));
                }
            }
            else
            {
                EmitInPlace(writer, type, point, CreateFor(type, section, "new " + ListType + elementName + ">()"),
                    target => EmitItems(writer, element, section, item => target + ".Add(" + item + ");", inner + "    "), inner);
            }
            writer.Append(indent).AppendLine("}");
            EmitEmptyValue(writer, type, section, point, parentCollection, indent);
        }

        // Upstream's sets: HashSet<T> and SortedSet<T> are collections it adds to; ISet<T> takes the items in place
        // (a new HashSet<T> when it held none), and IReadOnlySet<T> a new HashSet<T> after what it held. Behind a set
        // interface, only string and enum elements bind.
        private void EmitSet(StringBuilder writer, ITypeSymbol type, string section, Point point, bool parentCollection, string indent)
        {
            ITypeSymbol element = SetElement(type)!;
            string elementName = Display(element);
            var named = (INamedTypeSymbol)type;
            string inner = indent + "    ";
            writer.Append(indent).Append("if (" + Binder + "HasChildren(").Append(section).Append(", options, typeof(").Append(Display(type)).AppendLine(")))");
            writer.Append(indent).AppendLine("{");
            bool isInterface = named.TypeKind == TypeKind.Interface;
            if (isInterface && !IsBindableSetElement(element))
            {
                writer.Append(inner).AppendLine("// Upstream's BindSet binds only string and enum elements behind a set interface.");
            }
            else if (named.Name == "IReadOnlySet")
            {
                EmitCopy(writer, point, "new global::System.Collections.Generic.HashSet<" + elementName + ">()", (set, previous) =>
                    "foreach (var item in " + previous + ") " + set + ".Add(item);",
                    set => EmitItems(writer, element, section, item => "_ = " + set + ".Add(" + item + ");", inner + "    "), inner);
            }
            else
            {
                string concrete = (named.Name == "SortedSet" ? "global::System.Collections.Generic.SortedSet<" : "global::System.Collections.Generic.HashSet<") +
                    elementName + ">";
                EmitInPlace(writer, type, point, "new " + concrete + "()",
                    target => EmitItems(writer, element, section, item => "_ = " + target + ".Add(" + item + ");", inner + "    "), inner);
            }
            writer.Append(indent).AppendLine("}");
            EmitEmptyValue(writer, type, section, point, parentCollection, indent);
        }

        // Upstream's dictionaries: Dictionary<TKey, TValue> and IDictionary<TKey, TValue> take the entries in place (a
        // new Dictionary when they held none), IReadOnlyDictionary<TKey, TValue> a new Dictionary after what it held.
        // Only string, enum and integer keys bind; a Dictionary with another key is created empty.
        private void EmitDictionary(StringBuilder writer, ITypeSymbol type, string section, Point point, bool parentCollection, string indent)
        {
            (ITypeSymbol key, ITypeSymbol value) = DictionaryTypes(type)!.Value;
            string concrete = "global::System.Collections.Generic.Dictionary<" + Display(key) + ", " + Display(value) + ">";
            var named = (INamedTypeSymbol)type;
            string inner = indent + "    ";
            writer.Append(indent).Append("if (" + Binder + "HasChildren(").Append(section).Append(", options, typeof(").Append(Display(type)).AppendLine(")))");
            writer.Append(indent).AppendLine("{");
            if (!IsBindableKey(key))
            {
                writer.Append(inner).AppendLine("// Upstream's BindDictionary binds only string, enum and integer keys.");
                if (named.TypeKind != TypeKind.Interface) EmitInPlace(writer, type, point, CreateFor(type, section, "new " + concrete + "()"), _ => { }, inner);
            }
            else if (named.Name == "IReadOnlyDictionary")
            {
                EmitCopy(writer, point, "new " + concrete + "()", (map, previous) =>
                    "foreach (var pair in " + previous + ") " + map + ".Add(pair.Key, pair.Value);",
                    map => EmitEntries(writer, key, value, map, section, inner + "    "), inner);
            }
            else
            {
                EmitInPlace(writer, type, point, CreateFor(type, section, "new " + concrete + "()"),
                    map => EmitEntries(writer, key, value, map, section, inner + "    "), inner);
            }
            writer.Append(indent).AppendLine("}");
            EmitEmptyValue(writer, type, section, point, parentCollection, indent);
        }

        // A collection bound in place: the one the point holds, or a new one when it held none and is writable. A
        // collection class is filled through the interface upstream finds on it, a struct one in a box set back after.
        private void EmitInPlace(StringBuilder writer, ITypeSymbol type, Point point, string create, System.Action<string> bind, string indent)
        {
            string target = Fresh("target");
            INamedTypeSymbol? through = CollectionInterfaceOf(type);
            writer.Append(indent).Append(Display(through ?? type)).Append("? ").Append(target).Append(" = ").Append(point.Current ?? "null").AppendLine(";");
            if (point.Set is not null) writer.Append(indent).Append("if (").Append(target).Append(" is null) ").Append(target).Append(" = ").Append(create).AppendLine(";");
            writer.Append(indent).Append("if (").Append(target).AppendLine(" is not null)");
            writer.Append(indent).AppendLine("{");
            bind(target);
            if (point.Set is not null)
            {
                writer.Append(indent).Append("    ").AppendLine(point.Set(through is null ? target : "(" + Display(type) + ")" + target));
            }
            writer.Append(indent).AppendLine("}");
        }

        // How a collection the point holds none of is created: a collection class as upstream's CreateInstance creates
        // it, otherwise the given expression.
        private string CreateFor(ITypeSymbol type, string section, string create) =>
            _collectionIds.TryGetValue(Identity(type), out int id) ? "Create_" + id + "(" + section + ", options)" : create;

        // A read-only interface bound into a new collection after what the point held; a read-only point binds the
        // copy only when it held a value, and keeps what it held.
        private void EmitCopy(
            StringBuilder writer, Point point, string create, System.Func<string, string, string> copyFrom, System.Action<string> bind, string indent)
        {
            string target = Fresh("target");
            string previous = Fresh("previous");
            string current = point.Current ?? "null";
            writer.Append(indent).Append("if (").Append(point.Set is null ? current + " is not null" : "true").AppendLine(")");
            writer.Append(indent).AppendLine("{");
            writer.Append(indent).Append("    var ").Append(target).Append(" = ").Append(create).AppendLine(";");
            if (point.Current is not null)
            {
                writer.Append(indent).Append("    if (").Append(point.Current).Append(" is { } ").Append(previous).Append(") ")
                    .AppendLine(copyFrom(target, previous));
            }
            bind(target);
            if (point.Set is not null) writer.Append(indent).Append("    ").AppendLine(point.Set(target));
            writer.Append(indent).AppendLine("}");
        }

        // Upstream's BindInstance for a section without children whose value is empty: a collection item is a new
        // instance; an array or IEnumerable<T> that holds none becomes empty.
        private void EmitEmptyValue(StringBuilder writer, ITypeSymbol type, string section, Point point, bool parentCollection, string indent)
        {
            if (point.Set is null) return;
            string condition = point.Current is null ? "" : " && " + point.Current + " is null";
            if (parentCollection)
            {
                writer.Append(indent).Append("else if (" + Binder + "ValueIsEmpty(").Append(section).Append(')').Append(condition).AppendLine(")");
                writer.Append(indent).AppendLine("{");
                string? created = _collectionIds.TryGetValue(Identity(type), out int id)
                    ? "Create_" + id + "(" + section + ", options)"
                    : CreateCollection(writer, type, indent + "    ");
                if (created is not null) writer.Append(indent).Append("    ").AppendLine(point.Set(created));
                writer.Append(indent).AppendLine("}");
                return;
            }
            if (type is IArrayTypeSymbol || type is INamedTypeSymbol { Name: "IEnumerable" })
            {
                string value = Fresh("value");
                writer.Append(indent).Append("else if (" + Binder + "ValueIsPresent(").Append(section).Append(", out string? ").Append(value)
                    .Append(", out _) && ").Append(value).Append(" is { Length: 0 }").Append(condition).AppendLine(")");
                writer.Append(indent).AppendLine("{");
                writer.Append(indent).Append("    ").AppendLine(point.Set("new " + Display(CollectionElement(type)!) + "[0]"));
                writer.Append(indent).AppendLine("}");
            }
        }

        // Upstream's CreateInstance for a collection type, as an expression, or null after writing the throw it ends in:
        // an interface cannot be created, and an array's one constructor has a length no section supplies.
        private static string? CreateCollection(StringBuilder writer, ITypeSymbol type, string indent)
        {
            string typeName = Display(type);
            if (type is IArrayTypeSymbol)
            {
                writer.Append(indent).Append("throw " + Binder + "ParameterHasNoMatchingConfig(typeof(").Append(typeName).AppendLine("), \"length\");");
                return null;
            }
            if (type.TypeKind == TypeKind.Interface)
            {
                writer.Append(indent).Append("throw " + Binder + "CannotActivateAbstractOrInterface(typeof(").Append(typeName).AppendLine("));");
                return null;
            }
            return "new " + typeName + "()";
        }

        // Each child as upstream binds a collection item: a new point, added when binding set it; a failure skipped
        // unless ErrorOnUnknownConfiguration is set.
        private void EmitItems(StringBuilder writer, ITypeSymbol element, string section, System.Func<string, string> add, string indent)
        {
            string child = Fresh("child");
            string item = Fresh("item");
            string has = Fresh("has");
            writer.Append(indent).Append("foreach (" + SectionType + " ").Append(child).Append(" in ").Append(section).AppendLine(".GetChildren())");
            writer.Append(indent).AppendLine("{");
            writer.Append(indent).AppendLine("    try");
            writer.Append(indent).AppendLine("    {");
            writer.Append(indent).Append("        ").Append(Display(element)).Append(' ').Append(item).AppendLine(" = default!;");
            writer.Append(indent).Append("        bool ").Append(has).AppendLine(" = false;");
            EmitMember(writer, element, child, new Point(null, value => item + " = " + value + "; " + has + " = true;"), parentCollection: true, indent + "        ");
            writer.Append(indent).Append("        if (").Append(has).Append(") ").AppendLine(add(item));
            writer.Append(indent).AppendLine("    }");
            EmitCatch(writer, indent + "    ");
            writer.Append(indent).AppendLine("}");
        }

        // Each child as upstream's BindDictionary binds an entry: under its key, read as the key type, from the value
        // the dictionary holds there; a failure skipped unless ErrorOnUnknownConfiguration is set.
        private void EmitEntries(StringBuilder writer, ITypeSymbol key, ITypeSymbol value, string map, string section, string indent)
        {
            string child = Fresh("child");
            string entryKey = Fresh("key");
            string current = Fresh("current");
            writer.Append(indent).Append("foreach (" + SectionType + " ").Append(child).Append(" in ").Append(section).AppendLine(".GetChildren())");
            writer.Append(indent).AppendLine("{");
            writer.Append(indent).AppendLine("    try");
            writer.Append(indent).AppendLine("    {");
            string keyExpression = key.TypeKind == TypeKind.Enum
                ? "global::System.Enum.Parse<" + Display(key) + ">(" + child + ".Key, true)"
                : IntegerKey(key) is { } convert
                    ? "global::System.Convert." + convert + "(" + child + ".Key, global::System.Globalization.CultureInfo.CurrentCulture)"
                    : child + ".Key";
            writer.Append(indent).Append("        ").Append(Display(key)).Append(' ').Append(entryKey).Append(" = ").Append(keyExpression).AppendLine(";");
            writer.Append(indent).Append("        ").Append(map).Append(".TryGetValue(").Append(entryKey).Append(", out var ").Append(current).AppendLine(");");
            EmitMember(writer, value, child, new Point(current, assigned => map + "[" + entryKey + "] = " + assigned + ";"), parentCollection: true,
                indent + "        ");
            writer.Append(indent).AppendLine("    }");
            EmitCatch(writer, indent + "    ");
            writer.Append(indent).AppendLine("}");
        }

        private static void EmitCatch(StringBuilder writer, string indent)
        {
            writer.Append(indent).AppendLine("catch (global::System.Exception exception) when (options.ErrorOnUnknownConfiguration)");
            writer.Append(indent).AppendLine("{");
            writer.Append(indent).AppendLine("    throw " + Binder + "GeneralErrorWhenBinding(exception);");
            writer.Append(indent).AppendLine("}");
            writer.Append(indent).AppendLine("catch (global::System.Exception)");
            writer.Append(indent).AppendLine("{");
            writer.Append(indent).AppendLine("}");
        }

        // A parameter's default value as an expression, or null when it has none.
        private static string? DefaultValue(IParameterSymbol parameter)
        {
            if (!parameter.HasExplicitDefaultValue) return null;
            object? value = parameter.ExplicitDefaultValue;
            string cast = "(" + Display(parameter.Type) + ")";
            if (value is null) return "default!";
            string literal = value switch
            {
                bool flag => flag ? "true" : "false",
                string text => SymbolDisplay.FormatLiteral(text, quote: true),
                char character => SymbolDisplay.FormatLiteral(character, quote: true),
                float single when float.IsNaN(single) => "float.NaN",
                float single when float.IsPositiveInfinity(single) => "float.PositiveInfinity",
                float single when float.IsNegativeInfinity(single) => "float.NegativeInfinity",
                float single => single.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "F",
                double number when double.IsNaN(number) => "double.NaN",
                double number when double.IsPositiveInfinity(number) => "double.PositiveInfinity",
                double number when double.IsNegativeInfinity(number) => "double.NegativeInfinity",
                double number => number.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "D",
                decimal number => number.ToString(System.Globalization.CultureInfo.InvariantCulture) + "M",
                long number => number.ToString(System.Globalization.CultureInfo.InvariantCulture) + "L",
                ulong number => number.ToString(System.Globalization.CultureInfo.InvariantCulture) + "UL",
                uint number => number.ToString(System.Globalization.CultureInfo.InvariantCulture) + "U",
                System.IFormattable number => number.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
                _ => value.ToString() ?? "default",
            };
            return cast + "(" + literal + ")";
        }

        // The [TypeConverter] a type names, created as TypeDescriptor creates it: given the type when it takes one.
        private static string NewConverter(INamedTypeSymbol converter, ITypeSymbol type)
        {
            bool takesType = converter.InstanceConstructors.Any(constructor =>
                constructor.DeclaredAccessibility == Accessibility.Public && constructor.Parameters.Length == 1 &&
                constructor.Parameters[0].Type.ToDisplayString() == "System.Type");
            return "new " + Display(converter) + "(" + (takesType ? "typeof(" + Display(type) + ")" : "") + ")";
        }

        // The conversion of a string to the type, each upstream's TypeConverter's; a nullable's empty value is null.
        private string Parse(ITypeSymbol type, string value, string path)
        {
            if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
            {
                return "(" + value + ".Length == 0 ? (" + Display(type) + ")null : " + Parse(nullable.TypeArguments[0], value, path) + ")";
            }
            if (type.TypeKind == TypeKind.Enum)
            {
                return Binder + "ParseEnum<" + Display(type) + ">(" + value + ", " + path + ")";
            }
            if (ConverterOf(type) is { } converter)
            {
                return Binder + "ParseWithConverter<" + Display(type) + ">(" + NewConverter(converter, type) + ", " + value + ", " + path + ")";
            }
            string? parser = type.SpecialType switch
            {
                SpecialType.System_String or SpecialType.System_Object => null,
                SpecialType.System_Boolean => "ParseBoolean",
                SpecialType.System_Char => "ParseChar",
                SpecialType.System_SByte => "ParseSByte",
                SpecialType.System_Byte => "ParseByte",
                SpecialType.System_Int16 => "ParseInt16",
                SpecialType.System_UInt16 => "ParseUInt16",
                SpecialType.System_Int32 => "ParseInt32",
                SpecialType.System_UInt32 => "ParseUInt32",
                SpecialType.System_Int64 => "ParseInt64",
                SpecialType.System_UInt64 => "ParseUInt64",
                SpecialType.System_Single => "ParseSingle",
                SpecialType.System_Double => "ParseDouble",
                SpecialType.System_Decimal => "ParseDecimal",
                SpecialType.System_DateTime => "ParseDateTime",
                _ => Name(type) switch
                {
                    "System.DateTimeOffset" => "ParseDateTimeOffset",
                    "System.DateOnly" => "ParseDateOnly",
                    "System.TimeOnly" => "ParseTimeOnly",
                    "System.TimeSpan" => "ParseTimeSpan",
                    "System.Guid" => "ParseGuid",
                    "System.Uri" => "ParseUri",
                    "System.Version" => "ParseVersion",
                    "System.Half" => "ParseHalf",
                    "System.Int128" => "ParseInt128",
                    "System.UInt128" => "ParseUInt128",
                    "System.Globalization.CultureInfo" => "ParseCultureInfo",
                    _ => "",
                },
            };
            if (parser is null) return value;
            if (parser.Length == 0)
            {
                Unsupported.Add(Name(type));
                return "default!";
            }
            return Binder + parser + "(" + value + ", " + path + ")" + (parser == "ParseUri" ? "!" : "");
        }
    }
}
