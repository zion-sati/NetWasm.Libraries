// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace NetWasm.Microsoft.Extensions.DependencyInjection.Generator;

internal sealed record GeneratedApplicationMetadataInputs(
    IReadOnlyList<OpenGenericRegistrationInput> OpenGenericRegistrations,
    IReadOnlyList<ClosedGenericRequestInput> ClosedGenericRequests,
    IReadOnlyList<GenericMethodFact> GenericMethodFacts);

internal interface IGeneratedApplicationMetadataReader
{
    GeneratedApplicationMetadataInputs Read(Compilation compilation);
}

internal interface IGeneratedApplicationMetadataEmitter
{
    string Emit(
        IReadOnlyList<OpenGenericRegistrationInput> templates,
        IReadOnlyList<ClosedGenericRequestInput> requests,
        IReadOnlyList<GenericMethodFact> genericMethodFacts,
        Compilation compilation);
}

internal static class GeneratedApplicationMetadataNames
{
    internal const string OpenGenericRegistrationAttribute =
        "NetWasm.Generated.DependencyInjection.OpenGenericRegistrationAttribute";
    internal const string ClosedGenericRequestAttribute =
        "NetWasm.Generated.DependencyInjection.ClosedGenericRequestAttribute";
    internal const string GenericMethodFactAttribute =
        "NetWasm.Generated.DependencyInjection.GenericMethodFactAttribute";
}

/// <summary>Reads compile-time DI closure facts published by referenced libraries.</summary>
internal sealed class GeneratedApplicationMetadataReader : IGeneratedApplicationMetadataReader
{
    public GeneratedApplicationMetadataInputs Read(Compilation compilation)
    {
        Guard.NotNull(compilation, nameof(compilation));
        var templates = new Dictionary<string, OpenGenericRegistrationInput>(StringComparer.Ordinal);
        var requests = new Dictionary<string, ClosedGenericRequestInput>(StringComparer.Ordinal);
        var facts = new Dictionary<string, GenericMethodFact>(StringComparer.Ordinal);
        foreach (var reference in compilation.References)
        {
            if (compilation.GetAssemblyOrModuleSymbol(reference) is not IAssemblySymbol assembly)
            {
                continue;
            }

            foreach (var attribute in assembly.GetAttributes())
            {
                var attributeName = attribute.AttributeClass?.ToDisplayString();
                if (attributeName == GeneratedApplicationMetadataNames.OpenGenericRegistrationAttribute)
                {
                    var template = ReadTemplate(attribute);
                    templates[TemplateIdentity(template)] = template;
                }
                else if (attributeName == GeneratedApplicationMetadataNames.ClosedGenericRequestAttribute)
                {
                    var request = ReadRequest(attribute);
                    requests[RequestIdentity(request)] = request;
                }
                else if (attributeName == GeneratedApplicationMetadataNames.GenericMethodFactAttribute)
                {
                    var fact = ReadGenericMethodFact(attribute);
                    facts[fact.Identity] = fact;
                }
            }
        }

        return new GeneratedApplicationMetadataInputs(
            templates.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value).ToArray(),
            requests.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value).ToArray(),
            facts.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value).ToArray());
    }

    // GenericMethodFact(method, methodDisplay, kind, service, implementation, types, lifetime, serviceKey, unsupported)
    private static GenericMethodFact ReadGenericMethodFact(AttributeData attribute)
    {
        var arguments = attribute.ConstructorArguments;
        if (arguments.Length != 9 ||
            arguments[0].Value is not string method ||
            arguments[1].Value is not string methodDisplay ||
            arguments[2].Value is not string kindText ||
            !Enum.TryParse<GenericMethodFactKind>(kindText, out var kind) ||
            arguments[5].Kind != TypedConstantKind.Array)
        {
            throw new GeneratorDiagnosticException("NWDI018", "A referenced generic-method DI fact has invalid metadata.");
        }

        var types = ImmutableArray.CreateBuilder<INamedTypeSymbol>(arguments[5].Values.Length);
        foreach (var value in arguments[5].Values)
        {
            var type = value.Value as INamedTypeSymbol ??
                throw new GeneratorDiagnosticException("NWDI018", "A referenced generic-method DI fact names a type that is not a named type.");

            // typeof(IRepository<>) reads back as the unbound form; patterns construct from the definition.
            types.Add(type.IsUnboundGenericType ? type.OriginalDefinition : type);
        }

        var unsupported = ReadOptionalString(arguments[8]);
        var table = types.MoveToImmutable();
        TypePattern? service = null;
        TypePattern? implementation = null;
        if (unsupported is null)
        {
            var serviceText = ReadOptionalString(arguments[3]);
            var implementationText = ReadOptionalString(arguments[4]);
            service = serviceText is null ? null : TypePatterns.Parse(serviceText, table);
            implementation = implementationText is null ? null : TypePatterns.Parse(implementationText, table);
            if (service is null || (implementationText is not null && implementation is null))
            {
                throw new GeneratorDiagnosticException("NWDI018", $"A referenced generic-method DI fact for {methodDisplay} has a malformed type pattern.");
            }
        }

        return new GenericMethodFact(
            method,
            methodDisplay,
            kind,
            service,
            implementation,
            ReadOptionalString(arguments[6]),
            ReadOptionalString(arguments[7]),
            unsupported);
    }

    private static OpenGenericRegistrationInput ReadTemplate(AttributeData attribute)
    {
        if (attribute.ConstructorArguments.Length != 6 ||
            attribute.ConstructorArguments[0].Value is not INamedTypeSymbol serviceType ||
            attribute.ConstructorArguments[1].Value is not INamedTypeSymbol implementationType ||
            attribute.ConstructorArguments[2].Value is not INamedTypeSymbol factoryType ||
            attribute.ConstructorArguments[3].Value is not string lifetime)
        {
            throw new GeneratorDiagnosticException("NWDI018", "A referenced open-generic activation template has invalid metadata.");
        }

        return new OpenGenericRegistrationInput(
            serviceType.OriginalDefinition,
            implementationType.OriginalDefinition,
            lifetime,
            ReadOptionalString(attribute.ConstructorArguments[4]),
            ReadOptionalString(attribute.ConstructorArguments[5]),
            GetFactoryTypeName(factoryType));
    }

    private static ClosedGenericRequestInput ReadRequest(AttributeData attribute)
    {
        if (attribute.ConstructorArguments.Length != 2 ||
            attribute.ConstructorArguments[0].Value is not INamedTypeSymbol serviceType)
        {
            throw new GeneratorDiagnosticException("NWDI018", "A referenced closed-generic service request has invalid metadata.");
        }

        return new ClosedGenericRequestInput(serviceType, ReadOptionalString(attribute.ConstructorArguments[1]));
    }

    private static string? ReadOptionalString(TypedConstant value)
    {
        if (value.IsNull)
        {
            return null;
        }

        return value.Value as string ??
            throw new GeneratorDiagnosticException("NWDI018", "A referenced DI closure metadata string has an invalid value.");
    }

    private static string GetFactoryTypeName(INamedTypeSymbol factoryType)
    {
        var typeName = factoryType.MetadataName;
        var aritySeparator = typeName.IndexOf('`');
        if (aritySeparator >= 0)
        {
            typeName = typeName.Substring(0, aritySeparator);
        }

        var namespaceName = factoryType.ContainingNamespace.IsGlobalNamespace
            ? string.Empty
            : factoryType.ContainingNamespace.ToDisplayString() + ".";
        return "global::" + namespaceName + typeName;
    }

    private static string TemplateIdentity(OpenGenericRegistrationInput template) =>
        SymbolIdentity(template.ServiceType) + "|" + SymbolIdentity(template.ImplementationType) + "|" +
        template.ServiceKeyExpression;

    private static string RequestIdentity(ClosedGenericRequestInput request) =>
        SymbolIdentity(request.ServiceType) + "|" + request.ServiceKeyExpression;

    private static string SymbolIdentity(INamedTypeSymbol symbol) =>
        symbol.ContainingAssembly.Identity + "|" + symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
}

/// <summary>Emits immutable assembly metadata for downstream application closure.</summary>
internal sealed class GeneratedApplicationMetadataEmitter : IGeneratedApplicationMetadataEmitter
{
    private static readonly SymbolDisplayFormat TypeFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters);

    public string Emit(
        IReadOnlyList<OpenGenericRegistrationInput> templates,
        IReadOnlyList<ClosedGenericRequestInput> requests,
        IReadOnlyList<GenericMethodFact> genericMethodFacts,
        Compilation compilation)
    {
        Guard.NotNull(templates, nameof(templates));
        Guard.NotNull(requests, nameof(requests));
        Guard.NotNull(genericMethodFacts, nameof(genericMethodFacts));
        Guard.NotNull(compilation, nameof(compilation));
        var builder = new StringBuilder();
        builder.AppendLine("#nullable enable");
        foreach (var template in templates)
        {
            Guard.NotNull(template, nameof(templates));
            if (template.FactoryTypeName is null)
            {
                throw new GeneratorDiagnosticException("NWDI018", "An open-generic activation template is missing its generated factory identity.");
            }

            builder.Append("[assembly: global::")
                .Append(GeneratedApplicationMetadataNames.OpenGenericRegistrationAttribute)
                .Append("(typeof(")
                .Append(template.ServiceType.ConstructUnboundGenericType().ToDisplayString(TypeFormat))
                .Append("), typeof(")
                .Append(template.ImplementationType.ConstructUnboundGenericType().ToDisplayString(TypeFormat))
                .Append("), typeof(")
                .Append(template.FactoryTypeName)
                .Append(UnboundGenericSuffix(template.ImplementationType.Arity))
                .Append("), ")
                .Append(StringLiteral(template.Lifetime))
                .Append(", ")
                .Append(OptionalStringLiteral(template.Identity))
                .Append(", ")
                .Append(OptionalStringLiteral(template.ServiceKeyExpression))
                .AppendLine(")]");
        }

        foreach (var request in requests)
        {
            Guard.NotNull(request, nameof(requests));
            builder.Append("[assembly: global::")
                .Append(GeneratedApplicationMetadataNames.ClosedGenericRequestAttribute)
                .Append("(typeof(")
                .Append(request.ServiceType.ToDisplayString(TypeFormat))
                .Append("), ")
                .Append(OptionalStringLiteral(request.ServiceKeyExpression))
                .AppendLine(")]");
        }

        foreach (var fact in genericMethodFacts)
        {
            AppendGenericMethodFact(builder, fact, compilation);
        }

        builder.AppendLine("namespace NetWasm.Generated.DependencyInjection;");
        builder.AppendLine("[global::System.AttributeUsage(global::System.AttributeTargets.Assembly, AllowMultiple = true)]");
        builder.AppendLine("internal sealed class OpenGenericRegistrationAttribute : global::System.Attribute");
        builder.AppendLine("{");
        builder.AppendLine("    public OpenGenericRegistrationAttribute(global::System.Type serviceType, global::System.Type implementationType, global::System.Type factoryType, string lifetime, string? identity, string? serviceKeyExpression) { }");
        builder.AppendLine("}");
        builder.AppendLine("[global::System.AttributeUsage(global::System.AttributeTargets.Assembly, AllowMultiple = true)]");
        builder.AppendLine("internal sealed class ClosedGenericRequestAttribute : global::System.Attribute");
        builder.AppendLine("{");
        builder.AppendLine("    public ClosedGenericRequestAttribute(global::System.Type serviceType, string? serviceKeyExpression) { }");
        builder.AppendLine("}");
        builder.AppendLine("[global::System.AttributeUsage(global::System.AttributeTargets.Assembly, AllowMultiple = true)]");
        builder.AppendLine("internal sealed class GenericMethodFactAttribute : global::System.Attribute");
        builder.AppendLine("{");
        builder.AppendLine("    public GenericMethodFactAttribute(string method, string methodDisplay, string kind, string? service, string? implementation, global::System.Type[] types, string? lifetime, string? serviceKeyExpression, string? unsupported) { }");
        builder.AppendLine("}");
        return Guard.NormalizeLineEndings(builder.ToString());
    }

    // A fact whose types this assembly cannot write in a typeof(...) (a private nested type) is published as
    // unsupported, so a call that needs it fails by name.
    private static void AppendGenericMethodFact(StringBuilder builder, GenericMethodFact fact, Compilation compilation)
    {
        var writable = fact.Unsupported is null &&
            (fact.Service is null || TypePatterns.IsWritable(fact.Service, compilation)) &&
            (fact.Implementation is null || TypePatterns.IsWritable(fact.Implementation, compilation));
        var unsupported = fact.Unsupported ??
            (writable ? null : "names a type that is private to its declaring type");
        var types = new List<INamedTypeSymbol>();
        var service = unsupported is null && fact.Service is not null ? TypePatterns.Write(fact.Service, types) : null;
        var implementation = unsupported is null && fact.Implementation is not null ? TypePatterns.Write(fact.Implementation, types) : null;
        builder.Append("[assembly: global::")
            .Append(GeneratedApplicationMetadataNames.GenericMethodFactAttribute)
            .Append('(')
            .Append(StringLiteral(fact.Method)).Append(", ")
            .Append(StringLiteral(fact.MethodDisplay)).Append(", ")
            .Append(StringLiteral(fact.Kind.ToString())).Append(", ")
            .Append(OptionalStringLiteral(service)).Append(", ")
            .Append(OptionalStringLiteral(implementation)).Append(", ")
            .Append("new global::System.Type[] { ")
            .Append(string.Join(", ", types.Select(type => "typeof(" + (type.IsGenericType
                ? type.ConstructUnboundGenericType().ToDisplayString(TypeFormat)
                : type.ToDisplayString(TypeFormat)) + ")")))
            .Append(" }, ")
            .Append(OptionalStringLiteral(fact.Lifetime)).Append(", ")
            .Append(OptionalStringLiteral(fact.ServiceKeyExpression)).Append(", ")
            .Append(OptionalStringLiteral(unsupported))
            .AppendLine(")]");
    }

    private static string UnboundGenericSuffix(int arity) =>
        "<" + new string(',', arity - 1) + ">";

    private static string OptionalStringLiteral(string? value) => value is null ? "null" : StringLiteral(value);

    private static string StringLiteral(string value) => SymbolDisplay.FormatLiteral(value, quote: true);
}
