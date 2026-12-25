// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using NetWasm.Extensions.Generators;

namespace NetWasm.Microsoft.Extensions.Configuration.Binder.Generator;

// Binding code for the types a program binds, where upstream's binder reflects over them at run time: each binding
// call names its type, and the generated code binds that type's whole graph as upstream's reflection binder does.
[Generator(LanguageNames.CSharp)]
public sealed partial class NetWasmConfigurationBinderGenerator : IIncrementalGenerator
{
    private const string BinderOptionsName = "Microsoft.Extensions.Configuration.BinderOptions";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // Binding every call in a program to find the few that bind configuration would cost more than the rest of the
        // generator, so the name a call writes is read first.
        var nameReader = new InvocationNameReader();
        IncrementalValuesProvider<Request?> requests = context.SyntaxProvider
            .CreateSyntaxProvider(
                (node, _) => node is InvocationExpressionSyntax invocation && nameReader.Read(invocation) is
                    "Get" or "Bind" or "GetValue" or "Configure" or "BindConfiguration",
                static (syntaxContext, _) => ReadRequest(syntaxContext))
            .Where(static request => request is not null);

        context.RegisterSourceOutput(
            requests.Collect().Combine(context.CompilationProvider),
            static (productionContext, input) => Emit(productionContext, input.Left, input.Right));
    }

    // A type to bind, or a type GetValue reads that only generated code converts: an enum, a type whose
    // [TypeConverter] converts it, or a type no converter reads. NonPublic marks a call that may set
    // BindNonPublicProperties, so only the types such a call reaches carry the code that binds non-public properties.
    // ByType names the non-generic call (Get, Bind or GetValue) that names the type with typeof or as an instance's
    // static type, which binds by Type. A non-generic call whose type the generator cannot see carries its location.
    private sealed class Request
    {
        public Request(ITypeSymbol type, bool value, bool nonPublic, string? byType = null)
        {
            Type = type;
            Value = value;
            NonPublic = nonPublic;
            ByType = byType;
        }

        private Request(Location location, string call, bool nonPublic)
        {
            UnseenAt = location;
            ByType = call;
            NonPublic = nonPublic;
        }

        public ITypeSymbol? Type { get; }

        public bool Value { get; }

        public bool NonPublic { get; }

        public string? ByType { get; }

        public Location? UnseenAt { get; }

        public static Request Unseen(InvocationExpressionSyntax invocation, string call, bool nonPublic) =>
            new(invocation.GetLocation(), call, nonPublic);
    }

    private static Request? ReadRequest(GeneratorSyntaxContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (context.SemanticModel.GetSymbolInfo(invocation).Symbol is not IMethodSymbol method) return null;

        string containingType = method.ContainingType.ToDisplayString();
        if (containingType == "Microsoft.Extensions.Configuration.ConfigurationBinder" && method.TypeArguments.Length == 0 &&
            method.Name is "Get" or "Bind" or "GetValue")
        {
            return ReadTypeRequest(invocation, method, context.SemanticModel);
        }
        if (method.TypeArguments.Length != 1) return null;

        bool isBinder = containingType == "Microsoft.Extensions.Configuration.ConfigurationBinder" &&
            (method.Name == "Get" || method.Name == "Bind");
        bool isOptionsConfiguration =
            (containingType == "Microsoft.Extensions.DependencyInjection.OptionsConfigurationServiceCollectionExtensions" && method.Name == "Configure") ||
            (containingType == "Microsoft.Extensions.DependencyInjection.OptionsBuilderConfigurationExtensions" && method.Name is "Bind" or "BindConfiguration");
        if (containingType == "Microsoft.Extensions.Configuration.ConfigurationBinder" && method.Name == "GetValue")
        {
            return ValueRequest(method.TypeArguments[0], byType: null);
        }
        if (!isBinder && !isOptionsConfiguration) return null;

        return method.TypeArguments[0] is INamedTypeSymbol or IArrayTypeSymbol
            ? new Request(method.TypeArguments[0], value: false, MayBindNonPublic(invocation, context.SemanticModel))
            : null;
    }

    // The non-generic Get(Type), Bind(object) and GetValue(Type), as upstream has them: the type a typeof argument names,
    // or the static type of the instance Bind is given (behind its conversion to object). The overloads that forward to
    // one another inside ConfigurationBinder name no type of their own.
    private static Request? ReadTypeRequest(InvocationExpressionSyntax invocation, IMethodSymbol method, SemanticModel model)
    {
        if (SymbolEqualityComparer.Default.Equals(model.GetEnclosingSymbol(invocation.SpanStart)?.ContainingType, method.ContainingType)) return null;
        if (model.GetOperation(invocation) is not IInvocationOperation call) return null;
        bool binds = method.Name == "Bind";
        IArgumentOperation? argument = call.Arguments.FirstOrDefault(candidate => candidate.Parameter?.Name == (binds ? "instance" : "type"));
        if (argument is null) return null;
        bool nonPublic = method.Name != "GetValue" && MayBindNonPublic(invocation, model);
        IAssemblySymbol assembly = model.Compilation.Assembly;
        ITypeSymbol? named;
        if (binds)
        {
            IOperation instance = argument.Value;
            while (instance is IConversionOperation { Type.SpecialType: SpecialType.System_Object } conversion) instance = conversion.Operand;
            if (instance.ConstantValue is { HasValue: true, Value: null }) return null;
            named = instance.Type is { SpecialType: not SpecialType.System_Object } type ? type : null;
        }
        else
        {
            named = argument.Value is ITypeOfOperation typeOf ? typeOf.TypeOperand : null;
        }
        if (named is null || !IsNameableType(named, assembly)) return Request.Unseen(invocation, method.Name, nonPublic);
        return method.Name == "GetValue"
            ? ValueRequest(named, method.Name)
            : new Request(named, value: false, nonPublic, method.Name);
    }

    // A type generated code can name as it is: a class (not a static one), struct, interface or array the assembly can
    // reach, with no type parameter in it.
    private static bool IsNameableType(ITypeSymbol type, IAssemblySymbol assembly) =>
        type is INamedTypeSymbol { IsUnboundGenericType: false, IsStatic: false } or IArrayTypeSymbol && type.TypeKind != TypeKind.Error &&
        !IsUnsupported(type) && IsClosed(type) && IsNameable(type, assembly);

    // A type no type parameter is part of: its type arguments, those of the types containing it, an array's element.
    private static bool IsClosed(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => IsClosed(array.ElementType),
        INamedTypeSymbol named => named.TypeArguments.All(IsClosed) && (named.ContainingType is null || IsClosed(named.ContainingType)),
        _ => type.TypeKind != TypeKind.TypeParameter,
    };

    // GetValue's type when only generated code converts it: an enum, a type a [TypeConverter] names, or a type no
    // converter reads, which converts to null as upstream's TryConvertValue leaves it. GetValue<T> unboxes that null,
    // so a non-nullable struct no converter reads stays unconverted there.
    private static Request? ValueRequest(ITypeSymbol type, string? byType)
    {
        ITypeSymbol underlying = type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
            ? nullable.TypeArguments[0]
            : type;
        bool converts = EnumOf(underlying) is not null || ConverterOf(underlying) is not null ||
            IsUnconvertible(type) && (byType is not null || !type.IsValueType || IsNullable(type));
        return converts ? new Request(type, value: true, nonPublic: false, byType) : null;
    }

    // A type TypeDescriptor has no converter from a string for: a class, struct, interface or array (byte[] aside, which
    // upstream reads as base64), or a nullable of such a struct.
    private static bool IsUnconvertible(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable) type = nullable.TypeArguments[0];
        if (IsValue(type) || IsUnsupported(type)) return false;
        if (type is IArrayTypeSymbol array) return array.ElementType.SpecialType != SpecialType.System_Byte;
        return type is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Interface or TypeKind.Struct, IsUnboundGenericType: false };
    }

    // Whether a call passes BinderOptions a configuration that may set BindNonPublicProperties: an Action<BinderOptions>
    // that is not null and, written as a lambda or an anonymous method, names the property or hands its options on
    // (anything but reading or writing one of their properties). Any other delegate may set it.
    private static bool MayBindNonPublic(InvocationExpressionSyntax invocation, SemanticModel model)
    {
        foreach (ArgumentSyntax argument in invocation.ArgumentList.Arguments)
        {
            if (model.GetTypeInfo(argument.Expression).ConvertedType is not INamedTypeSymbol { Name: "Action", TypeArguments.Length: 1 } action ||
                action.TypeArguments[0].WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString() != BinderOptionsName)
            {
                continue;
            }
            if (model.GetConstantValue(argument.Expression) is { HasValue: true, Value: null }) continue;
            if (argument.Expression is not AnonymousFunctionExpressionSyntax function) return true;
            var parameters = new HashSet<string>(function switch
            {
                SimpleLambdaExpressionSyntax simple => new[] { simple.Parameter.Identifier.ValueText },
                ParenthesizedLambdaExpressionSyntax lambda => lambda.ParameterList.Parameters.Select(parameter => parameter.Identifier.ValueText),
                AnonymousMethodExpressionSyntax method => method.ParameterList?.Parameters.Select(parameter => parameter.Identifier.ValueText) ??
                    Enumerable.Empty<string>(),
                _ => Enumerable.Empty<string>(),
            });
            foreach (IdentifierNameSyntax name in function.DescendantNodes().OfType<IdentifierNameSyntax>())
            {
                if (name.Identifier.ValueText == "BindNonPublicProperties") return true;
                if (parameters.Contains(name.Identifier.ValueText) &&
                    !(name.Parent is MemberAccessExpressionSyntax access && access.Expression == name))
                    return true;
            }
        }
        return false;
    }

    // A type a call binds, merged over every call that names it: whether one may set BindNonPublicProperties, and
    // whether a non-generic Get or Bind names it.
    private sealed class Root
    {
        public Root(ITypeSymbol type)
        {
            Type = type;
        }

        public ITypeSymbol Type { get; }

        public bool NonPublic { get; set; }

        public bool GetsByType { get; set; }

        public bool BindsByType { get; set; }
    }

    // The non-generic calls whose type the generator cannot see, by name, and whether such a Get or Bind may set
    // BindNonPublicProperties.
    private sealed class UnseenCalls
    {
        public bool Get { get; set; }

        public bool Bind { get; set; }

        public bool NonPublic { get; set; }

        public bool GetValue { get; set; }
    }

    private static void Emit(SourceProductionContext context, ImmutableArray<Request?> input, Compilation compilation)
    {
        var roots = new List<Root>();
        var rootIndexes = new Dictionary<string, int>();
        var values = new List<ITypeSymbol>();
        var valueTypes = new HashSet<string>();
        var typeValues = new List<ITypeSymbol>();
        var typeValueTypes = new HashSet<string>();
        var unseen = new UnseenCalls();
        foreach (Request? request in input)
        {
            if (request is null) continue;
            if (request.UnseenAt is { } location)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    new DiagnosticDescriptor("NWCFG012", "NetWasm configuration binding",
                        "The NetWasm configuration binding generator cannot see the type this ConfigurationBinder.{0} call binds; it binds only the types other calls bind, and throws NotSupportedException for any other",
                        "NetWasm.Configuration", DiagnosticSeverity.Warning, true),
                    location, request.ByType));
                if (request.ByType == "Get") unseen.Get = true;
                else if (request.ByType == "Bind") unseen.Bind = true;
                else unseen.GetValue = true;
                unseen.NonPublic |= request.NonPublic;
                continue;
            }
            string identity = Identity(request.Type!);
            if (request.Value)
            {
                if (request.ByType is not null)
                {
                    if (typeValueTypes.Add(identity)) typeValues.Add(request.Type!);
                }
                else if (valueTypes.Add(identity))
                {
                    values.Add(request.Type!);
                }
                continue;
            }
            if (!rootIndexes.TryGetValue(identity, out int index))
            {
                rootIndexes.Add(identity, index = roots.Count);
                roots.Add(new Root(request.Type!));
            }
            roots[index].NonPublic |= request.NonPublic;
            roots[index].GetsByType |= request.ByType == "Get";
            roots[index].BindsByType |= request.ByType == "Bind";
        }

        // A GetValue(Type) call the generator cannot see converts any type another GetValue call reads.
        if (unseen.GetValue)
        {
            foreach (ITypeSymbol value in values)
            {
                if (typeValueTypes.Add(Identity(value))) typeValues.Add(value);
            }
        }

        if (roots.Count == 0 && values.Count == 0 && typeValues.Count == 0) return;

        var emitter = new Emitter(roots, values, typeValues, unseen, compilation);
        context.AddSource("NetWasm.Configuration.Binding.g.cs", emitter.Emit());
        foreach (string unsupported in emitter.Unsupported)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                new DiagnosticDescriptor("NWCFG011", "NetWasm configuration binding",
                    "The NetWasm configuration binding generator cannot convert a configuration value to '{0}'",
                    "NetWasm.Configuration", DiagnosticSeverity.Error, true),
                Location.None, unsupported));
        }
        foreach ((INamedTypeSymbol type, INamedTypeSymbol bound) in emitter.Unnameable)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                new DiagnosticDescriptor("NWCFG013", "NetWasm configuration binding",
                    "'{0}' derives from or implements '{1}', which configuration binds, but generated code cannot name it; binding an instance of it throws NotSupportedException",
                    "NetWasm.Configuration", DiagnosticSeverity.Warning, true),
                type.Locations.FirstOrDefault() ?? Location.None, type.ToDisplayString(), bound.ToDisplayString()));
        }
    }
}
