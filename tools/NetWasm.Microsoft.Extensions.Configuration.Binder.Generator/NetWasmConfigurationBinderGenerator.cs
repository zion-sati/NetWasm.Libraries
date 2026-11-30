// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace NetWasm.Microsoft.Extensions.Configuration.Binder.Generator;

[Generator(LanguageNames.CSharp)]
public sealed class NetWasmConfigurationBinderGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValuesProvider<Request?> requests = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => node is InvocationExpressionSyntax,
                static (syntaxContext, _) => ReadRequest(syntaxContext))
            .Where(static request => request is not null);

        context.RegisterSourceOutput(
            requests.Collect(),
            static (productionContext, input) => Emit(productionContext, input));
    }

    // A type to bind, or a type GetValue<T> reads that only generated code converts, as an enum or a type whose
    // [TypeConverter] converts it.
    private sealed class Request
    {
        public Request(INamedTypeSymbol type, bool value)
        {
            Type = type;
            Value = value;
        }

        public INamedTypeSymbol Type { get; }

        public bool Value { get; }
    }

    private static Request? ReadRequest(GeneratorSyntaxContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (context.SemanticModel.GetSymbolInfo(invocation).Symbol is not IMethodSymbol method || method.TypeArguments.Length != 1)
        {
            return null;
        }

        string containingType = method.ContainingType.ToDisplayString();
        bool isBinder = containingType == "Microsoft.Extensions.Configuration.ConfigurationBinder" &&
            (method.Name == "Get" || method.Name == "Bind");
        bool isOptionsConfiguration =
            (containingType == "Microsoft.Extensions.DependencyInjection.OptionsConfigurationServiceCollectionExtensions" && method.Name == "Configure") ||
            (containingType == "Microsoft.Extensions.DependencyInjection.OptionsBuilderConfigurationExtensions" && method.Name is "Bind" or "BindConfiguration");
        if (containingType == "Microsoft.Extensions.Configuration.ConfigurationBinder" && method.Name == "GetValue" &&
            method.TypeArguments[0] is INamedTypeSymbol valueType &&
            (EnumOf(valueType) is not null || Emitter.ConverterOf(valueType) is not null))
        {
            return new Request(valueType, value: true);
        }
        if (!isBinder && !isOptionsConfiguration) return null;

        return method.TypeArguments[0] is INamedTypeSymbol type ? new Request(type, value: false) : null;
    }

    private static void Emit(SourceProductionContext context, ImmutableArray<Request?> input)
    {
        var types = new List<INamedTypeSymbol>();
        var values = new List<INamedTypeSymbol>();
        foreach (Request? request in input)
        {
            if (request is { Value: true } &&
                !values.Any(existing => SymbolEqualityComparer.Default.Equals(existing, request.Type)))
            {
                values.Add(request.Type);
                continue;
            }
            INamedTypeSymbol? type = request?.Type;
            if (type is null || request!.Value || types.Any(existing => SymbolEqualityComparer.Default.Equals(existing, type))) continue;
            if (type.TypeKind != TypeKind.Class)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    new DiagnosticDescriptor("NWCFG010", "NetWasm configuration binding", "Only class configuration targets are supported by the NetWasm generator.", "NetWasm.Configuration", DiagnosticSeverity.Error, true),
                    Location.None));
                continue;
            }

            types.Add(type);
        }

        if (types.Count == 0 && values.Count == 0) return;

        var emitter = new Emitter(types, values);
        context.AddSource("NetWasm.Configuration.Binding.g.cs", emitter.Emit());
        foreach (string unsupported in emitter.Unsupported)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                new DiagnosticDescriptor("NWCFG011", "NetWasm configuration binding",
                    "The NetWasm configuration binding generator cannot convert a configuration value to '{0}'",
                    "NetWasm.Configuration", DiagnosticSeverity.Error, true),
                Location.None, unsupported));
        }
    }

    // The enum a type is, or that a nullable type wraps.
    private static INamedTypeSymbol? EnumOf(ITypeSymbol type) => type switch
    {
        INamedTypeSymbol { TypeKind: TypeKind.Enum } named => named,
        INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable =>
            nullable.TypeArguments[0] as INamedTypeSymbol is { TypeKind: TypeKind.Enum } underlying ? underlying : null,
        _ => null,
    };

    private sealed class Emitter
    {
        private const string Binder = "global::Microsoft.Extensions.Configuration.ConfigurationBinder.";
        private const string Section = "global::Microsoft.Extensions.Configuration.IConfigurationSection";

        private readonly List<INamedTypeSymbol> _roots;
        private readonly List<INamedTypeSymbol> _values;
        private readonly List<INamedTypeSymbol> _objects = new();
        private readonly Dictionary<string, int> _ids = new();
        private readonly StringBuilder _accessors = new();
        private readonly Dictionary<string, string> _accessorNames = new();

        public Emitter(List<INamedTypeSymbol> roots, List<INamedTypeSymbol> values)
        {
            _roots = roots;
            _values = values;
            foreach (INamedTypeSymbol root in roots) VisitObject(root);
        }

        // The value types nothing here can convert, by name.
        public SortedSet<string> Unsupported { get; } = new(System.StringComparer.Ordinal);

        // How upstream's binder treats a type: a value its TypeConverter converts, a dictionary, a set, a collection or
        // an object whose properties bind.
        private enum Kind
        {
            Value,
            Dictionary,
            Set,
            Collection,
            Object,
        }

        public string Emit()
        {
            var body = new StringBuilder();
            foreach (INamedTypeSymbol objectType in _objects) EmitObject(body, objectType);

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
            foreach (INamedTypeSymbol root in _roots)
            {
                string typeName = Display(root);
                writer.Append("        " + Binder + "Register<")
                    .Append(typeName).Append(">(Bind_").Append(_ids[Identity(root)]).Append(", Apply_").Append(_ids[Identity(root)]).AppendLine(");");
            }
            foreach (INamedTypeSymbol value in _values)
            {
                writer.Append("        " + Binder + "RegisterValue<")
                    .Append(Display(value)).Append(">(static (value, path) => ").Append(Parse(value, "value", "path")).AppendLine(");");
            }

            writer.AppendLine("    }");
            writer.Append(body);
            writer.Append(_accessors);
            writer.AppendLine("}");
            return writer.ToString();
        }

        private void VisitObject(INamedTypeSymbol type)
        {
            string identity = Identity(type);
            if (_ids.ContainsKey(identity)) return;
            _ids.Add(identity, _objects.Count);
            _objects.Add(type);
            foreach (IPropertySymbol property in Properties(type)) VisitMember(property.Type);
            if (BindingConstructor(type) is { } constructor)
            {
                foreach (IParameterSymbol parameter in constructor.Parameters) VisitMember(parameter.Type);
            }
        }

        private void VisitMember(ITypeSymbol type)
        {
            switch (KindOf(type))
            {
                case Kind.Object:
                    VisitObject((INamedTypeSymbol)type);
                    break;
                case Kind.Dictionary:
                    VisitMember(DictionaryTypes(type)!.Value.Value);
                    break;
                case Kind.Set:
                    VisitMember(SetElement(type)!);
                    break;
                case Kind.Collection:
                    VisitMember(CollectionElement(type)!);
                    break;
            }
        }

        // Upstream's CreateInstance: a type with a public parameterless constructor is created with it; one public
        // constructor with parameters is called with each parameter bound from the section of its name.
        private static IMethodSymbol? BindingConstructor(INamedTypeSymbol type)
        {
            if (type.IsAbstract) return null;
            IMethodSymbol[] constructors = PublicConstructors(type);
            return constructors.Length == 1 && constructors[0].Parameters.Length > 0 ? constructors[0] : null;
        }

        private static IMethodSymbol[] PublicConstructors(INamedTypeSymbol type) =>
            type.InstanceConstructors.Where(constructor => constructor.DeclaredAccessibility == Accessibility.Public).ToArray();

        private void EmitObject(StringBuilder writer, INamedTypeSymbol type)
        {
            int id = _ids[Identity(type)];
            string typeName = Display(type);
            IMethodSymbol? bindingConstructor = null;
            writer.Append("    private static ").Append(typeName).Append(" Bind_").Append(id)
                .AppendLine("(global::Microsoft.Extensions.Configuration.IConfiguration configuration, global::Microsoft.Extensions.Configuration.BinderOptions options)");
            writer.AppendLine("    {");
            IMethodSymbol[] constructors = PublicConstructors(type);
            bool hasParameterless = constructors.Any(constructor => constructor.Parameters.Length == 0);
            if (type.IsAbstract)
            {
                writer.Append("        throw " + Binder + "CannotActivateAbstractOrInterface(typeof(").Append(typeName).AppendLine("));");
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
                bindingConstructor = constructors[0];
                EmitConstructorBinding(writer, type, id, bindingConstructor);
            }
            else
            {
                IMethodSymbol parameterless = constructors.First(constructor => constructor.Parameters.Length == 0);
                writer.Append("        var result = ").Append(Construct(type, id, parameterless, System.Array.Empty<string>())).AppendLine(";");
                writer.Append("        Apply_").Append(id).AppendLine("(configuration, options, result);");
                writer.AppendLine("        return result;");
            }
            writer.AppendLine("    }");

            HashSet<string> constructorNames = bindingConstructor is null
                ? new HashSet<string>(System.StringComparer.Ordinal)
                : new HashSet<string>(bindingConstructor.Parameters.Select(parameter => parameter.Name), System.StringComparer.Ordinal);
            if (bindingConstructor is not null)
            {
                writer.Append("    private static void Apply_").Append(id)
                    .Append("(global::Microsoft.Extensions.Configuration.IConfiguration configuration, global::Microsoft.Extensions.Configuration.BinderOptions options, ")
                    .Append(typeName).Append(" result) => Apply_").Append(id).AppendLine("(configuration, options, result, false);");
            }
            writer.Append("    private static void Apply_").Append(id)
                .Append("(global::Microsoft.Extensions.Configuration.IConfiguration configuration, global::Microsoft.Extensions.Configuration.BinderOptions options, ")
                .Append(typeName).Append(" result").Append(bindingConstructor is null ? "" : ", bool constructed").AppendLine(")");
            writer.AppendLine("    {");
            // Upstream's BindProperties: with ErrorOnUnknownConfiguration, a child no property of the instance's type is
            // named after (any property, matched ignoring case) fails.
            writer.AppendLine("        if (options.ErrorOnUnknownConfiguration)");
            writer.Append("            " + Binder + "ThrowOnUnknownConfiguration(configuration, result.GetType(), new string[] { ")
                .Append(string.Join(", ", AllPropertyNames(type).Select(name => "\"" + Escape(name) + "\""))).AppendLine(" });");
            int propertyIndex = 0;
            foreach (IPropertySymbol property in Properties(type))
            {
                if (property.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == "Microsoft.Extensions.Configuration.ConfigurationIgnoreAttribute")) continue;
                string suffix = id + "_" + propertyIndex++;
                bool readable = property.GetMethod is { DeclaredAccessibility: Accessibility.Public };
                IPropertySymbol current = property;
                if (constructorNames.Contains(property.Name))
                {
                    // Upstream leaves a property its constructor bound, only setting it again to what its getter returns.
                    writer.AppendLine("        if (constructed)");
                    writer.AppendLine("        {");
                    if (readable) writer.Append("            ").AppendLine(Assign(type, current, "result." + property.Name));
                    writer.AppendLine("        }");
                    writer.AppendLine("        else");
                    writer.AppendLine("        {");
                    EmitMember(writer, property.Type, "configuration.GetSection(\"" + Escape(PropertyKey(property)) + "\")", suffix,
                        readable ? "result." + property.Name : null, expression => Assign(type, current, expression), "            ");
                    writer.AppendLine("        }");
                    continue;
                }
                EmitMember(writer, property.Type, "configuration.GetSection(\"" + Escape(PropertyKey(property)) + "\")", suffix,
                    readable ? "result." + property.Name : null, expression => Assign(type, current, expression), "        ");
            }

            writer.AppendLine("    }");
        }

        private void EmitConstructorBinding(StringBuilder writer, INamedTypeSymbol type, int id, IMethodSymbol constructor)
        {
            string typeName = Display(type);
            if (constructor.Parameters.FirstOrDefault(parameter => parameter.RefKind != RefKind.None) is { } byReference)
            {
                writer.Append("        throw " + Binder + "CannotBindToConstructorParameter(typeof(").Append(typeName).Append("), \"")
                    .Append(Escape(byReference.Name)).AppendLine("\");");
                return;
            }
            var names = new HashSet<string>(AllPropertyNames(type), System.StringComparer.OrdinalIgnoreCase);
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
                EmitMember(writer, parameter.Type, "configuration.GetSection(\"" + Escape(parameter.Name) + "\")", "p" + id + "_" + index,
                    existing: null, expression => argument + " = " + expression + "; " + bound + " = true;", "        ");
                // Upstream's BindParameter: a parameter its section leaves null takes its default value, or fails.
                bool nullable = parameter.Type.IsReferenceType ||
                    parameter.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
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
            writer.Append("        var result = ").Append(Construct(type, id, constructor, arguments)).AppendLine(";");
            writer.Append("        Apply_").Append(id).AppendLine("(configuration, options, result, true);");
            writer.AppendLine("        return result;");
        }

        // A constructor call; one that leaves required members unset goes through an accessor, as reflection ignores them.
        private string Construct(INamedTypeSymbol type, int id, IMethodSymbol constructor, IReadOnlyList<string> arguments)
        {
            bool required = AllMembers(type).Any(member => member is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true }) &&
                !constructor.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute");
            if (!required) return "new " + Display(type) + "(" + string.Join(", ", arguments) + ")";
            string name = "Create_" + id;
            if (!_accessorNames.ContainsKey(name))
            {
                _accessorNames.Add(name, name);
                _accessors.AppendLine("    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Constructor)]");
                _accessors.Append("    private static extern ").Append(Display(type)).Append(' ').Append(name).Append('(')
                    .Append(string.Join(", ", constructor.Parameters.Select((parameter, index) => Display(parameter.Type) + " value" + index)))
                    .AppendLine(");");
            }
            return name + "(" + string.Join(", ", arguments) + ")";
        }

        // A property's assignment; an init-only setter is called through an accessor, as reflection calls it.
        private string Assign(INamedTypeSymbol owner, IPropertySymbol property, string expression)
        {
            if (property.SetMethod is not { IsInitOnly: true } setter) return "result." + property.Name + " = " + expression + ";";
            string key = Identity(property.ContainingType) + "." + property.Name;
            if (!_accessorNames.TryGetValue(key, out string? name))
            {
                name = "Set_" + _ids[Identity(owner)] + "_" + _accessorNames.Count;
                _accessorNames.Add(key, name);
                _accessors.Append("    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Method, Name = \"")
                    .Append(setter.Name).AppendLine("\")]");
                _accessors.Append("    private static extern void ").Append(name).Append('(').Append(Display(property.ContainingType))
                    .Append(" target, ").Append(Display(property.Type)).AppendLine(" value);");
            }
            return name + "(result, " + expression + ");";
        }

        // One member, a property or a constructor parameter, bound from its section as upstream's BindInstance binds it.
        private void EmitMember(
            StringBuilder writer, ITypeSymbol type, string sectionExpression, string suffix, string? existing,
            System.Func<string, string> assign, string indent)
        {
            string section = "section_" + suffix;
            writer.Append(indent).Append("var ").Append(section).Append(" = ").Append(sectionExpression).AppendLine(";");
            switch (KindOf(type))
            {
                case Kind.Object:
                {
                    int nested = _ids[Identity(type)];
                    writer.Append(indent).Append("if (" + Binder + "HasChildren(").Append(section).Append(", options, typeof(")
                        .Append(Display(type)).AppendLine(")))");
                    writer.Append(indent).AppendLine("{");
                    if (existing is not null)
                    {
                        writer.Append(indent).Append("    var existing_").Append(suffix).Append(" = ").Append(existing).AppendLine(";");
                        writer.Append(indent).Append("    if (existing_").Append(suffix).Append(" is null) ")
                            .AppendLine(assign("Bind_" + nested + "(" + section + ", options)"));
                        writer.Append(indent).Append("    else Apply_").Append(nested).Append('(').Append(section)
                            .Append(", options, existing_").Append(suffix).AppendLine(");");
                    }
                    else
                    {
                        writer.Append(indent).Append("    ").AppendLine(assign("Bind_" + nested + "(" + section + ", options)"));
                    }
                    writer.Append(indent).AppendLine("}");
                    break;
                }
                case Kind.Dictionary:
                    writer.Append(indent).Append("if (global::Microsoft.Extensions.Configuration.ConfigurationExtensions.Exists(").Append(section).AppendLine("))");
                    writer.Append(indent).AppendLine("{");
                    EmitDictionary(writer, type, section, suffix, existing, assign, indent + "    ");
                    writer.Append(indent).AppendLine("}");
                    break;
                case Kind.Set:
                    writer.Append(indent).Append("if (global::Microsoft.Extensions.Configuration.ConfigurationExtensions.Exists(").Append(section).AppendLine("))");
                    writer.Append(indent).AppendLine("{");
                    EmitSet(writer, type, section, suffix, existing, assign, indent + "    ");
                    writer.Append(indent).AppendLine("}");
                    break;
                case Kind.Collection:
                    writer.Append(indent).Append("if (global::Microsoft.Extensions.Configuration.ConfigurationExtensions.Exists(").Append(section).AppendLine("))");
                    writer.Append(indent).AppendLine("{");
                    EmitCollection(writer, type, section, suffix, existing, assign, indent + "    ");
                    writer.Append(indent).AppendLine("}");
                    break;
                default:
                    writer.Append(indent).Append("if (" + Binder + "ValueIsPresent(").Append(section).AppendLine("))");
                    writer.Append(indent).AppendLine("{");
                    writer.Append(indent).Append("    var value_").Append(suffix).Append(" = ").Append(section).AppendLine(".Value;");
                    writer.Append(indent).Append("    ").AppendLine(assign("value_" + suffix + " is null ? default! : " +
                        Parse(type, "value_" + suffix, section + ".Path")));
                    writer.Append(indent).AppendLine("}");
                    break;
            }
        }

        // An element of a collection, a set or a dictionary: each child as upstream binds an item, created when it is
        // an object, a failure skipped unless ErrorOnUnknownConfiguration is set.
        private string Element(ITypeSymbol element) => KindOf(element) == Kind.Object
            ? "Bind_" + _ids[Identity(element)] + "(child, options)"
            : "child.Value is null ? default! : " + Parse(element, "child.Value", "child.Path");

        private void EmitItems(StringBuilder writer, ITypeSymbol element, string section, string add, string indent)
        {
            writer.Append(indent).Append("foreach (" + Section + " child in ").Append(section).AppendLine(".GetChildren())");
            writer.Append(indent).AppendLine("{");
            writer.Append(indent).Append("    try { ").Append(add).Append('(').Append(Element(element)).AppendLine("); }");
            writer.Append(indent).AppendLine("    catch (global::System.Exception exception) when (options.ErrorOnUnknownConfiguration)");
            writer.Append(indent).AppendLine("    {");
            writer.Append(indent).AppendLine("        throw " + Binder + "GeneralErrorWhenBinding(exception);");
            writer.Append(indent).AppendLine("    }");
            writer.Append(indent).AppendLine("    catch (global::System.Exception)");
            writer.Append(indent).AppendLine("    {");
            writer.Append(indent).AppendLine("    }");
            writer.Append(indent).AppendLine("}");
        }

        // As upstream binds a collection: an array or a read-only interface becomes a new array after what it held; a
        // list, IList<T> or ICollection<T> gets the items added, a new List<T> when it held none. A byte[] with a value
        // is base64.
        private void EmitCollection(
            StringBuilder writer, ITypeSymbol type, string section, string suffix, string? existing,
            System.Func<string, string> assign, string indent)
        {
            ITypeSymbol element = CollectionElement(type)!;
            string elementName = Display(element);
            bool base64 = Name(type) == "byte[]";
            if (base64)
            {
                writer.Append(indent).Append("if (").Append(section).AppendLine(".Value is { } base64)");
                writer.Append(indent).Append("    ").AppendLine(assign(Binder + "ParseBase64(base64, " + section + ".Path)"));
                writer.Append(indent).AppendLine("else");
                writer.Append(indent).AppendLine("{");
                indent += "    ";
            }
            string list = "values_" + suffix;
            bool appended = type is IArrayTypeSymbol || type is INamedTypeSymbol { Name: "IEnumerable" or "IReadOnlyList" or "IReadOnlyCollection" };
            if (appended)
            {
                writer.Append(indent).Append("var ").Append(list).Append(" = new global::System.Collections.Generic.List<").Append(elementName).AppendLine(">();");
                if (existing is not null)
                {
                    writer.Append(indent).Append("if (").Append(existing).Append(" is { } previous_").Append(suffix).Append(") ")
                        .Append(list).Append(".AddRange(previous_").Append(suffix).AppendLine(");");
                }
                EmitItems(writer, element, section, list + ".Add", indent);
                writer.Append(indent).AppendLine(assign(list + ".ToArray()"));
            }
            else
            {
                writer.Append(indent).Append(Display(type)).Append(' ').Append(list).Append(" = ")
                    .Append(existing is null ? "" : existing + " ?? ").Append("new global::System.Collections.Generic.List<").Append(elementName).AppendLine(">();");
                EmitItems(writer, element, section, list + ".Add", indent);
                writer.Append(indent).AppendLine(assign(list));
            }
            if (base64)
            {
                writer.Append(indent.Substring(4)).AppendLine("}");
            }
        }

        // As upstream binds a set: into the one it holds, or a new HashSet<T> (SortedSet<T> for one); an
        // IReadOnlySet<T> becomes a new HashSet<T> after what it held.
        private void EmitSet(
            StringBuilder writer, ITypeSymbol type, string section, string suffix, string? existing,
            System.Func<string, string> assign, string indent)
        {
            ITypeSymbol element = SetElement(type)!;
            string elementName = Display(element);
            string set = "set_" + suffix;
            string concrete = (type is INamedTypeSymbol { Name: "SortedSet" } ? "global::System.Collections.Generic.SortedSet<" : "global::System.Collections.Generic.HashSet<")
                + elementName + ">";
            if (type is INamedTypeSymbol { Name: "IReadOnlySet" })
            {
                writer.Append(indent).Append("var ").Append(set).Append(" = new ").Append(concrete).AppendLine("();");
                if (existing is not null)
                {
                    writer.Append(indent).Append("if (").Append(existing).Append(" is { } previous_").Append(suffix).Append(") ")
                        .Append(set).Append(".UnionWith(previous_").Append(suffix).AppendLine(");");
                }
            }
            else
            {
                writer.Append(indent).Append(Display(type)).Append(' ').Append(set).Append(" = ")
                    .Append(existing is null ? "" : existing + " ?? ").Append("new ").Append(concrete).AppendLine("();");
            }
            EmitItems(writer, element, section, "_ = " + set + ".Add", indent);
            writer.Append(indent).AppendLine(assign(set));
        }

        // As upstream binds a dictionary: into the one the member holds, or a new one, each child by its key.
        private void EmitDictionary(
            StringBuilder writer, ITypeSymbol type, string section, string suffix, string? existing,
            System.Func<string, string> assign, string indent)
        {
            (ITypeSymbol key, ITypeSymbol value) = DictionaryTypes(type)!.Value;
            string concrete = "global::System.Collections.Generic.Dictionary<" + Display(key) + ", " + Display(value) + ">";
            bool readable = existing is not null && type is INamedTypeSymbol { Name: "Dictionary" or "IDictionary" };
            string map = "map_" + suffix;
            writer.Append(indent).Append("var ").Append(map).Append(" = ")
                .Append(readable ? existing + " ?? " : "").Append("new ").Append(concrete).AppendLine("();");
            writer.Append(indent).Append("foreach (" + Section + " child in ").Append(section).AppendLine(".GetChildren())");
            writer.Append(indent).AppendLine("{");
            writer.Append(indent).Append("    var key = ").Append(Parse(key, "child.Key", "child.Path")).AppendLine(";");
            if (KindOf(value) == Kind.Object)
            {
                int nested = _ids[Identity(value)];
                writer.Append(indent).Append("    if (").Append(map).AppendLine(".TryGetValue(key, out var existing) && existing is not null)");
                writer.Append(indent).Append("        Apply_").Append(nested).AppendLine("(child, options, existing);");
                writer.Append(indent).AppendLine("    else");
                writer.Append(indent).Append("        ").Append(map).Append("[key] = Bind_").Append(nested).AppendLine("(child, options);");
            }
            else
            {
                writer.Append(indent).AppendLine("    var value = child.Value;");
                writer.Append(indent).AppendLine("    if (value is not null)");
                writer.Append(indent).Append("        ").Append(map).Append("[key] = ").Append(Parse(value, "value", "child.Path")).AppendLine(";");
            }
            writer.Append(indent).AppendLine("}");
            writer.Append(indent).AppendLine(assign(map));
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

        private static Kind KindOf(ITypeSymbol type)
        {
            if (IsValue(type)) return Kind.Value;
            if (DictionaryTypes(type) is not null) return Kind.Dictionary;
            if (SetElement(type) is not null) return Kind.Set;
            if (CollectionElement(type) is not null) return Kind.Collection;
            return type is INamedTypeSymbol { TypeKind: TypeKind.Class } ? Kind.Object : Kind.Value;
        }

        // The types upstream's TypeDescriptor converts from a string: its intrinsic converters, enums, nullables of
        // them and any type a [TypeConverter] names.
        private static bool IsValue(ITypeSymbol type)
        {
            if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable) return IsValue(nullable.TypeArguments[0]);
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
                or "System.Uri" or "System.Version" or "System.Half" or "System.Int128" or "System.UInt128" or "System.Globalization.CultureInfo"
                || ConverterOf(type) is not null;
        }

        // The converter a [TypeConverter(typeof(...))] on the type or a base names, as TypeDescriptor finds it.
        public static INamedTypeSymbol? ConverterOf(ITypeSymbol type)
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
                bool takesType = converter.InstanceConstructors.Any(constructor =>
                    constructor.DeclaredAccessibility == Accessibility.Public && constructor.Parameters.Length == 1 &&
                    constructor.Parameters[0].Type.ToDisplayString() == "System.Type");
                return Binder + "ParseWithConverter<" + Display(type) + ">(new " + Display(converter) + "(" +
                    (takesType ? "typeof(" + Display(type) + ")" : "") + "), " + value + ", " + path + ")";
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
                    "byte[]" => "ParseBase64",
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

        // The properties binding sets: public, settable (init-only included) and not indexers, base types' too.
        private static IEnumerable<IPropertySymbol> Properties(INamedTypeSymbol type)
        {
            var properties = new List<IPropertySymbol>();
            var names = new HashSet<string>(System.StringComparer.Ordinal);
            for (INamedTypeSymbol? current = type;
                 current is not null && current.SpecialType != SpecialType.System_Object;
                 current = current.BaseType)
            {
                foreach (IPropertySymbol property in current.GetMembers().OfType<IPropertySymbol>())
                {
                    if (!property.IsStatic && !property.IsIndexer && property.SetMethod is not null &&
                        property.SetMethod.DeclaredAccessibility == Accessibility.Public && names.Add(property.Name))
                        properties.Add(property);
                }
            }

            return properties.OrderBy(property => property.Name, System.StringComparer.Ordinal);
        }

        // Upstream's GetAllProperties: every instance property of the type and its bases, by name.
        private static IEnumerable<string> AllPropertyNames(INamedTypeSymbol type) => AllMembers(type)
            .OfType<IPropertySymbol>().Where(property => !property.IsStatic).Select(property => property.MetadataName).Distinct();

        private static IEnumerable<ISymbol> AllMembers(INamedTypeSymbol type)
        {
            for (INamedTypeSymbol? current = type;
                 current is not null && current.SpecialType != SpecialType.System_Object;
                 current = current.BaseType)
            {
                foreach (ISymbol member in current.GetMembers()) yield return member;
            }
        }

        // A dictionary's key and value types: Dictionary, IDictionary or IReadOnlyDictionary.
        private static (ITypeSymbol Key, ITypeSymbol Value)? DictionaryTypes(ITypeSymbol type) =>
            type is INamedTypeSymbol { TypeArguments.Length: 2 } named &&
            named.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic" &&
            named.Name is "Dictionary" or "IDictionary" or "IReadOnlyDictionary"
                ? (named.TypeArguments[0], named.TypeArguments[1])
                : null;

        // A set's element type: HashSet, SortedSet, ISet or IReadOnlySet.
        private static ITypeSymbol? SetElement(ITypeSymbol type) =>
            type is INamedTypeSymbol { TypeArguments.Length: 1 } named &&
            named.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic" &&
            named.Name is "HashSet" or "SortedSet" or "ISet" or "IReadOnlySet"
                ? named.TypeArguments[0]
                : null;

        // A collection's element type: an array, List, IList, ICollection, IEnumerable, IReadOnlyList or
        // IReadOnlyCollection.
        private static ITypeSymbol? CollectionElement(ITypeSymbol type)
        {
            if (type is IArrayTypeSymbol { Rank: 1 } array) return array.ElementType;
            if (type is INamedTypeSymbol { TypeArguments.Length: 1 } named &&
                named.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic" &&
                named.Name is "List" or "IList" or "ICollection" or "IEnumerable" or "IReadOnlyList" or "IReadOnlyCollection")
                return named.TypeArguments[0];
            return null;
        }

        private static string PropertyKey(IPropertySymbol property)
        {
            foreach (AttributeData attribute in property.GetAttributes())
            {
                if (attribute.AttributeClass?.ToDisplayString() == "Microsoft.Extensions.Configuration.ConfigurationKeyNameAttribute" &&
                    attribute.ConstructorArguments.Length == 1 && attribute.ConstructorArguments[0].Value is string name)
                    return name;
            }
            return property.Name;
        }

        private static string Display(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        // A type's name without its nullable annotation, as "System.Uri" for Uri?.
        private static string Name(ITypeSymbol type) =>
            type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString();

        private static string Identity(ITypeSymbol type) =>
            type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
