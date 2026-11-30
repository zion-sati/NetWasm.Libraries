// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace NetWasm.Microsoft.Extensions.DependencyInjection.Generator;

internal sealed record GeneratedApplicationInputs(
    IReadOnlyList<RegistrationSyntaxInput> Registrations,
    IReadOnlyList<GeneratedSequenceModel> Sequences,
    IReadOnlyList<OpenGenericRegistrationInput> OpenGenericRegistrations,
    IReadOnlyList<ClosedGenericRequestInput> ClosedGenericRequests,
    IReadOnlyList<GenericMethodFact> PublishedGenericMethodFacts);

internal interface IRegistrationInvocationReader
{
    GeneratedApplicationInputs Read(
        Compilation compilation,
        ImmutableArray<InvocationExpressionSyntax> invocations,
        IReadOnlyList<GenericMethodFact> referencedGenericMethodFacts);
}

/// <summary>Reads ordinary MEDI calls into the existing generation pipeline's semantic inputs.</summary>
internal sealed class RegistrationInvocationReader : IRegistrationInvocationReader
{
    private const string ActivatorUtilitiesType = "Microsoft.Extensions.DependencyInjection.ActivatorUtilities";
    private const string ServiceCollectionExtensions =
        "Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions";
    private const string ServiceCollectionDescriptorExtensions =
        "Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions";
    private const string ServiceDescriptorType = "Microsoft.Extensions.DependencyInjection.ServiceDescriptor";
    private const string ServiceProviderExtensions =
        "Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions";
    private const string ServiceProviderKeyedExtensions =
        "Microsoft.Extensions.DependencyInjection.ServiceProviderKeyedServiceExtensions";
    private const string HttpClientFactoryServiceCollectionExtensions =
        "Microsoft.Extensions.DependencyInjection.HttpClientFactoryServiceCollectionExtensions";
    private const string HttpClientBuilderExtensions =
        "Microsoft.Extensions.DependencyInjection.HttpClientBuilderExtensions";
    private const string ServiceProviderContract = "System.IServiceProvider";
    private const string KeyedServiceProviderContract =
        "Microsoft.Extensions.DependencyInjection.IKeyedServiceProvider";

    private static readonly SymbolDisplayFormat TypeFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters);

    public GeneratedApplicationInputs Read(
        Compilation compilation,
        ImmutableArray<InvocationExpressionSyntax> invocations,
        IReadOnlyList<GenericMethodFact> referencedGenericMethodFacts)
    {
        Guard.NotNull(compilation, nameof(compilation));
        Guard.NotNull(referencedGenericMethodFacts, nameof(referencedGenericMethodFacts));
        var registrations = new Dictionary<string, RegistrationSyntaxInput>(StringComparer.Ordinal);
        var sequences = new Dictionary<string, GeneratedSequenceModel>(StringComparer.Ordinal);
        var openGenericRegistrations = new Dictionary<string, OpenGenericRegistrationInput>(StringComparer.Ordinal);
        var closedGenericRequests = new Dictionary<string, ClosedGenericRequestInput>(StringComparer.Ordinal);
        var genericMethodFacts = new List<GenericMethodFact>();
        var callSites = new List<GenericMethodCallSite>();
        foreach (var invocationSyntax in invocations)
        {
            var semanticModel = compilation.GetSemanticModel(invocationSyntax.SyntaxTree);
            if (semanticModel.GetOperation(invocationSyntax) is not IInvocationOperation invocation)
            {
                continue;
            }

            ReadCallSite(invocation, callSites);
            ReadServiceRequest(invocation, sequences, closedGenericRequests, genericMethodFacts);
            if (TryReadActivationRequest(invocation, out var activation))
            {
                // ActivatorUtilities activates a type no registration names: its activation metadata is emitted like a
                // registration's, and nothing is registered. A registration of the type itself, before or after, keeps
                // its own lifetime.
                var activationKey = RegistrationKey(activation);
                if (!registrations.ContainsKey(activationKey))
                {
                    registrations[activationKey] = activation;
                }
                AddConstructorRequests(activation, sequences, closedGenericRequests);
                continue;
            }

            if (!TryReadRegistration(invocation, out var registration, out var openGenericRegistration, out var genericMethodFact))
            {
                continue;
            }

            if (genericMethodFact is not null)
            {
                genericMethodFacts.Add(genericMethodFact);
                continue;
            }

            if (openGenericRegistration is not null)
            {
                openGenericRegistrations[OpenRegistrationKey(openGenericRegistration)] = openGenericRegistration;
                continue;
            }

            var key = RegistrationKey(registration);
            registrations[key] = registration;
            AddConstructorRequests(registration, sequences, closedGenericRequests);
        }

        // The registrations and requests generic methods make for their type arguments, closed where this compilation
        // calls them with closed ones, and published for the methods that pass their own type parameters on.
        var resolution = new GenericMethodFactResolver().Resolve(genericMethodFacts, referencedGenericMethodFacts, callSites);
        foreach (var (service, implementation, lifetime, serviceKeyExpression) in resolution.Registrations)
        {
            var closed = new RegistrationSyntaxInput(service, implementation, Identity: null, lifetime, serviceKeyExpression);
            RequireNameable(closed, "a generic method's registration closed here");
            registrations[RegistrationKey(closed)] = closed;
            AddConstructorRequests(closed, sequences, closedGenericRequests);
        }

        foreach (var (service, serviceKeyExpression) in resolution.Requests)
        {
            AddServiceRequest(service, serviceKeyExpression, sequences, closedGenericRequests);
        }

        return new GeneratedApplicationInputs(
            registrations.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value).ToArray(),
            sequences.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value).ToArray(),
            openGenericRegistrations.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value).ToArray(),
            closedGenericRequests.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value).ToArray(),
            resolution.Published);
    }

    // A call of a generic method, or of a member of a generic type, with the type arguments it passes: a generic
    // method's facts close or move to the caller through it.
    private static void ReadCallSite(IInvocationOperation invocation, List<GenericMethodCallSite> callSites)
    {
        var called = invocation.TargetMethod.ReducedFrom is null
            ? invocation.TargetMethod
            : invocation.TargetMethod.GetConstructedReducedFrom() ?? invocation.TargetMethod;
        if (!called.IsGenericMethod && !called.ContainingType.IsGenericType)
        {
            return;
        }

        callSites.Add(new GenericMethodCallSite(
            GenericMethodFact.DeclarationId(called),
            called.OriginalDefinition.ToDisplayString(),
            called.TypeArguments,
            called.ContainingType.TypeArguments,
            EnclosingMethod(invocation),
            invocation.Syntax.GetLocation()));
    }

    // The method whose body holds the operation, through any lambdas and local functions around it.
    private static IMethodSymbol? EnclosingMethod(IOperation operation)
    {
        var symbol = operation.SemanticModel?.GetEnclosingSymbol(operation.Syntax.SpanStart);
        while (symbol is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction })
        {
            symbol = symbol.ContainingSymbol;
        }

        return symbol as IMethodSymbol;
    }

    // Generated code lives outside the registering type and reaches the assembly's public and internal types only.
    private static void RequireNameable(RegistrationSyntaxInput registration, string what)
    {
        foreach (var type in new[] { registration.ServiceType, registration.ImplementationType })
        {
            if (!IsNameableFromGeneratedCode(type))
            {
                throw new GeneratorDiagnosticException(
                    "NWDI022",
                    $"The DI registration of {registration.ImplementationType.ToDisplayString()} as {registration.ServiceType.ToDisplayString()} " +
                    $"({what}) cannot be activated by generated code: {type.ToDisplayString()} is private or protected; " +
                    "generated code reaches public and internal types only.");
            }
        }
    }

    private static bool TryReadRegistration(
        IInvocationOperation invocation,
        out RegistrationSyntaxInput registration,
        out OpenGenericRegistrationInput? openGenericRegistration,
        out GenericMethodFact? genericMethodFact)
    {
        registration = null!;
        openGenericRegistration = null;
        genericMethodFact = null;
        var target = invocation.TargetMethod.ReducedFrom ?? invocation.TargetMethod;
        var containingType = target.ContainingType.ToDisplayString();
        if (TryReadHttpClientActivation(invocation, containingType, target.Name, out registration))
        {
            return true;
        }

        // The collection's Add*/TryAdd* calls, and ServiceDescriptor's factories, whatever adds the descriptor
        // (TryAddEnumerable, Add, Replace): the descriptor names the activation.
        string lifetime;
        if (containingType is ServiceDescriptorType && target.Name is "Describe" or "DescribeKeyed")
        {
            if (!TryReadConstantLifetime(invocation, out lifetime))
            {
                throw new GeneratorDiagnosticException(
                    "NWDI010",
                    $"ServiceDescriptor.{target.Name} at '{invocation.Syntax.GetLocation().GetLineSpan()}' needs a constant ServiceLifetime for generated activation.");
            }
        }
        else if (containingType is not (ServiceCollectionExtensions or ServiceCollectionDescriptorExtensions or ServiceDescriptorType) ||
            !TryGetLifetime(target.Name, out lifetime))
        {
            return false;
        }

        // A registration activates a type only when its arguments name nothing but the collection, types, a key and a
        // lifetime. An instance or a factory argument hands the container the object or the code that makes it,
        // whatever the parameter is called (TryAddSingleton<TService>(collection, TService instance) names it in lower
        // case).
        if (target.Parameters.Any(parameter => !IsCollectionTypeOrKeyParameter(parameter)))
        {
            return false;
        }

        ITypeSymbol serviceType;
        ITypeSymbol implementationType;
        var typeArguments = invocation.TargetMethod.TypeArguments;
        if (typeArguments.Length == 2)
        {
            serviceType = typeArguments[0];
            implementationType = typeArguments[1];
        }
        else if (typeArguments.Length == 1)
        {
            serviceType = typeArguments[0];
            implementationType = serviceType;
        }
        else
        {
            serviceType = ReadTypeOperand(invocation, "serviceType", "service");
            implementationType = TryReadTypeOperand(invocation, ["implementationType"], out var implementation)
                ? implementation
                : serviceType;
        }

        var serviceKeyExpression = target.Name.IndexOf("Keyed", StringComparison.Ordinal) >= 0
            ? ReadServiceKeyExpression(invocation)
            : null;

        // A registration of the enclosing generic method's type parameters (AddHostedService<THostedService>) is a
        // fact about that method, closed where a call passes closed type arguments.
        if (GenericTypeShape.ContainsTypeParameter(serviceType) || GenericTypeShape.ContainsTypeParameter(implementationType))
        {
            var enclosing = EnclosingMethod(invocation) ?? throw new GeneratorDiagnosticException(
                "NWDI010",
                $"DI registration of type parameters at '{invocation.Syntax.GetLocation().GetLineSpan()}' is outside a method.");
            genericMethodFact = GenericMethodFact.For(
                enclosing,
                GenericMethodFactKind.Registration,
                serviceType,
                implementationType,
                lifetime,
                serviceKeyExpression);
            return true;
        }

        var namedService = RequireNamedType(serviceType, invocation.Syntax);
        var namedImplementation = RequireNamedType(implementationType, invocation.Syntax);
        if (namedService.IsUnboundGenericType || namedImplementation.IsUnboundGenericType)
        {
            if (!namedService.IsUnboundGenericType || !namedImplementation.IsUnboundGenericType)
            {
                throw new GeneratorDiagnosticException(
                    "NWDI013",
                    "Open-generic registrations require both service and implementation to be generic definitions.");
            }

            openGenericRegistration = new OpenGenericRegistrationInput(
                namedService.OriginalDefinition,
                namedImplementation.OriginalDefinition,
                lifetime,
                ServiceKeyExpression: serviceKeyExpression);
            return true;
        }

        registration = new RegistrationSyntaxInput(
            namedService,
            namedImplementation,
            Identity: null,
            lifetime,
            serviceKeyExpression);
        RequireNameable(registration, $"at '{invocation.Syntax.GetLocation().GetLineSpan()}'");
        return true;
    }

    // ServiceDescriptor.Describe(..., ServiceLifetime lifetime) with a constant lifetime.
    private static bool TryReadConstantLifetime(IInvocationOperation invocation, out string lifetime)
    {
        lifetime = string.Empty;
        var argument = invocation.Arguments.FirstOrDefault(candidate => candidate.Parameter?.Name == "lifetime");
        if (argument is null || !Unwrap(argument.Value).ConstantValue.HasValue ||
            Unwrap(argument.Value).ConstantValue.Value is not int value)
        {
            return false;
        }

        lifetime = value switch
        {
            0 => "Singleton",
            1 => "Scoped",
            2 => "Transient",
            _ => string.Empty,
        };
        return lifetime.Length != 0;
    }

    private static bool TryReadHttpClientActivation(
        IInvocationOperation invocation,
        string containingType,
        string methodName,
        out RegistrationSyntaxInput registration)
    {
        registration = null!;
        if (containingType is not (HttpClientFactoryServiceCollectionExtensions or HttpClientBuilderExtensions) ||
            methodName is not ("AddHttpClient" or "AddTypedClient" or "AddHttpMessageHandler" or "ConfigurePrimaryHttpMessageHandler"))
        {
            return false;
        }

        var typeArguments = invocation.TargetMethod.TypeArguments;
        if (typeArguments.Length == 0 || typeArguments.Any(static type => type.TypeKind == TypeKind.TypeParameter))
        {
            return false;
        }

        var serviceType = RequireNamedType(typeArguments[0], invocation.Syntax);
        var implementationType = typeArguments.Length > 1
            ? RequireNamedType(typeArguments[1], invocation.Syntax)
            : serviceType;
        registration = new RegistrationSyntaxInput(
            serviceType,
            implementationType,
            Identity: null,
            Lifetime: "Transient");
        return true;
    }

    private static bool IsCollectionTypeOrKeyParameter(IParameterSymbol parameter) =>
        parameter.Type.ToDisplayString() is "Microsoft.Extensions.DependencyInjection.IServiceCollection" or "System.Type"
            or "Microsoft.Extensions.DependencyInjection.ServiceLifetime" ||
        parameter.Name == "serviceKey";

    private static bool TryGetLifetime(string methodName, out string lifetime)
    {
        if (methodName.EndsWith("Singleton", StringComparison.Ordinal))
        {
            lifetime = "Singleton";
            return true;
        }

        if (methodName.EndsWith("Scoped", StringComparison.Ordinal))
        {
            lifetime = "Scoped";
            return true;
        }

        if (methodName.EndsWith("Transient", StringComparison.Ordinal))
        {
            lifetime = "Transient";
            return true;
        }

        lifetime = string.Empty;
        return false;
    }

    private static ITypeSymbol ReadTypeOperand(IInvocationOperation invocation, params string[] parameterNames) =>
        TryReadTypeOperand(invocation, parameterNames, out var type)
            ? type
            : throw new GeneratorDiagnosticException(
                "NWDI010",
                "Implementation-type DI registrations require a statically known typeof(...) service and implementation type.");

    private static bool TryReadTypeOperand(
        IInvocationOperation invocation,
        IReadOnlyList<string> parameterNames,
        out ITypeSymbol type)
    {
        foreach (var argument in invocation.Arguments)
        {
            if (argument.Parameter is not null &&
                parameterNames.Contains(argument.Parameter.Name, StringComparer.Ordinal) &&
                Unwrap(argument.Value) is ITypeOfOperation typeOf)
            {
                type = typeOf.TypeOperand;
                return true;
            }
        }

        type = null!;
        return false;
    }

    private static INamedTypeSymbol ReadTypeArgument(
        IInvocationOperation invocation,
        params string[] parameterNames)
    {
        if (TryReadTypeArgument(invocation, parameterNames, out var type))
        {
            return type;
        }

        throw new GeneratorDiagnosticException(
            "NWDI010",
            "Implementation-type DI registrations require a statically known typeof(...) service and implementation type.");
    }

    private static bool TryReadTypeArgument(
        IInvocationOperation invocation,
        string parameterName,
        out INamedTypeSymbol type) =>
        TryReadTypeArgument(invocation, [parameterName], out type);

    private static bool TryReadTypeArgument(
        IInvocationOperation invocation,
        IReadOnlyList<string> parameterNames,
        out INamedTypeSymbol type)
    {
        foreach (var argument in invocation.Arguments)
        {
            if (argument.Parameter is null ||
                !parameterNames.Contains(argument.Parameter.Name, StringComparer.Ordinal))
            {
                continue;
            }

            var value = Unwrap(argument.Value);
            if (value is ITypeOfOperation typeOf)
            {
                type = RequireNamedType(typeOf.TypeOperand, argument.Syntax);
                return true;
            }
        }

        type = null!;
        return false;
    }

    private static IOperation Unwrap(IOperation operation)
    {
        while (operation is IConversionOperation conversion)
        {
            operation = conversion.Operand;
        }

        return operation;
    }

    private static INamedTypeSymbol RequireNamedType(ITypeSymbol type, SyntaxNode syntax) =>
        type as INamedTypeSymbol ?? throw new GeneratorDiagnosticException(
            "NWDI010",
            $"DI registration type '{type.ToDisplayString()}' at '{syntax.GetLocation().GetLineSpan()}' is not a closed named type.");

    private static string? ReadServiceKeyExpression(IInvocationOperation invocation)
    {
        var argument = invocation.Arguments.FirstOrDefault(candidate => candidate.Parameter?.Name == "serviceKey")
            ?? throw new GeneratorDiagnosticException("NWDI007", "A keyed DI registration is missing its service key.");
        var value = Unwrap(argument.Value);
        if (value is IPropertyReferenceOperation property &&
            property.Property.Name == "AnyKey" &&
            property.Property.ContainingType.ToDisplayString() == "Microsoft.Extensions.DependencyInjection.KeyedService")
        {
            return "global::Microsoft.Extensions.DependencyInjection.KeyedService.AnyKey";
        }

        if (!value.ConstantValue.HasValue)
        {
            throw new GeneratorDiagnosticException("NWDI007", "Generated keyed registrations require a compile-time constant service key.");
        }

        return FormatConstant(value.Type, value.ConstantValue.Value);
    }

    private static string FormatConstant(ITypeSymbol? type, object? value)
    {
        if (value is null)
        {
            return "null";
        }

        if (type?.TypeKind == TypeKind.Enum)
        {
            return "(" + type.ToDisplayString(TypeFormat) + ")" +
                Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        return value switch
        {
            string text => SymbolDisplay.FormatLiteral(text, quote: true),
            char character => SymbolDisplay.FormatLiteral(character, quote: true),
            bool boolean => boolean ? "true" : "false",
            sbyte number => "(sbyte)" + number.ToString(CultureInfo.InvariantCulture),
            byte number => "(byte)" + number.ToString(CultureInfo.InvariantCulture),
            short number => "(short)" + number.ToString(CultureInfo.InvariantCulture),
            ushort number => "(ushort)" + number.ToString(CultureInfo.InvariantCulture),
            int number => number.ToString(CultureInfo.InvariantCulture),
            uint number => number.ToString(CultureInfo.InvariantCulture) + "U",
            long number => number.ToString(CultureInfo.InvariantCulture) + "L",
            ulong number => number.ToString(CultureInfo.InvariantCulture) + "UL",
            float number => number.ToString("R", CultureInfo.InvariantCulture) + "F",
            double number => number.ToString("R", CultureInfo.InvariantCulture) + "D",
            decimal number => number.ToString(CultureInfo.InvariantCulture) + "M",
            _ => throw new GeneratorDiagnosticException("NWDI007", "Generated keyed registrations require a supported constant service key."),
        };
    }

    private static void AddConstructorRequests(
        RegistrationSyntaxInput registration,
        IDictionary<string, GeneratedSequenceModel> sequences,
        IDictionary<string, ClosedGenericRequestInput> requests)
    {
        foreach (var constructor in registration.ImplementationType.InstanceConstructors)
        {
            if (constructor.DeclaredAccessibility != Accessibility.Public)
            {
                continue;
            }

            foreach (var parameter in constructor.Parameters)
            {
                var serviceKeyExpression = ReadParameterServiceKeyExpression(
                    parameter,
                    registration.ServiceKeyExpression);
                AddServiceRequest(parameter.Type, serviceKeyExpression, sequences, requests);
            }
        }
    }

    private static void ReadServiceRequest(
        IInvocationOperation invocation,
        IDictionary<string, GeneratedSequenceModel> sequences,
        IDictionary<string, ClosedGenericRequestInput> requests,
        List<GenericMethodFact> genericMethodFacts)
    {
        var target = invocation.TargetMethod.ReducedFrom ?? invocation.TargetMethod;
        if (!IsServiceRequestMethod(target))
        {
            return;
        }

        // A Type computed at run time is left to the container, which resolves any service, and any IEnumerable<T>,
        // at run time as upstream does.
        ITypeSymbol requestedType;
        if (invocation.TargetMethod.TypeArguments.Length == 1)
        {
            requestedType = invocation.TargetMethod.TypeArguments[0];
        }
        else if (!TryReadTypeOperand(invocation, ["serviceType"], out requestedType))
        {
            return;
        }

        var serviceKeyExpression = target.Name.IndexOf("Keyed", StringComparison.Ordinal) >= 0
            ? ReadServiceKeyExpression(invocation)
            : null;
        if (target.Name is "GetServices" or "GetKeyedServices")
        {
            var enumerable = invocation.SemanticModel?.Compilation.GetTypeByMetadataName("System.Collections.Generic.IEnumerable`1");
            if (enumerable is null)
            {
                return;
            }

            requestedType = enumerable.Construct(requestedType);
        }

        // A request of the enclosing generic method's type parameters (Configure<TDep> requesting TDep) is a fact
        // about that method, closed where a call passes closed type arguments; an open-generic service it closes
        // (IOptionsMonitor<TOptions>) then has its activation generated there.
        if (GenericTypeShape.ContainsTypeParameter(requestedType))
        {
            if (EnclosingMethod(invocation) is { } enclosing)
            {
                genericMethodFacts.Add(GenericMethodFact.For(
                    enclosing,
                    GenericMethodFactKind.Request,
                    requestedType,
                    implementation: null,
                    lifetime: null,
                    serviceKeyExpression));
            }

            return;
        }

        AddServiceRequest(requestedType, serviceKeyExpression, sequences, requests);
    }

    // ActivatorUtilities.CreateInstance, GetServiceOrCreateInstance and CreateFactory, generic or with a typeof(...)
    // instance type: the type to activate, as a registration of itself. A type the call site does not name statically,
    // or one generated code cannot construct, is left to run time, which reports it.
    private static bool TryReadActivationRequest(IInvocationOperation invocation, out RegistrationSyntaxInput activation)
    {
        activation = null!;
        var target = invocation.TargetMethod.ReducedFrom ?? invocation.TargetMethod;
        if (target.ContainingType.ToDisplayString() != ActivatorUtilitiesType ||
            target.Name is not ("CreateInstance" or "GetServiceOrCreateInstance" or "CreateFactory"))
        {
            return false;
        }

        INamedTypeSymbol? type = null;
        if (invocation.TargetMethod.TypeArguments.Length == 1)
        {
            type = invocation.TargetMethod.TypeArguments[0] as INamedTypeSymbol;
        }
        else if (TryReadTypeArgument(invocation, "instanceType", out var instanceType))
        {
            type = instanceType;
        }

        if (type is null ||
            type.TypeKind != TypeKind.Class ||
            type.IsAbstract ||
            type.IsStatic ||
            type.IsUnboundGenericType ||
            GenericTypeShape.ContainsTypeParameter(type) ||
            !IsNameableFromGeneratedCode(type) ||
            !type.InstanceConstructors.Any(constructor => constructor.DeclaredAccessibility == Accessibility.Public))
        {
            return false;
        }

        activation = new RegistrationSyntaxInput(type, type, Identity: null, "Transient", ServiceKeyExpression: null);
        return true;
    }

    private static bool IsServiceRequestMethod(IMethodSymbol target)
    {
        if (target.Name is not ("GetService" or "GetRequiredService" or "GetServices" or
            "GetKeyedService" or "GetRequiredKeyedService" or "GetKeyedServices"))
        {
            return false;
        }

        var containingType = target.ContainingType.ToDisplayString();
        if (containingType is ServiceProviderExtensions or ServiceProviderKeyedExtensions)
        {
            return true;
        }

        return containingType is ServiceProviderContract or KeyedServiceProviderContract ||
            target.ContainingType.AllInterfaces.Any(@interface =>
                @interface.ToDisplayString() is ServiceProviderContract or KeyedServiceProviderContract);
    }

    private static void AddServiceRequest(
        ITypeSymbol candidate,
        string? serviceKeyExpression,
        IDictionary<string, GeneratedSequenceModel> sequences,
        IDictionary<string, ClosedGenericRequestInput> requests)
    {
        if (candidate is not INamedTypeSymbol named)
        {
            return;
        }

        if (named.TypeArguments.Length == 1 &&
            named.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.IEnumerable<T>")
        {
            // A sequence of a type the generated code cannot name (a private nested type) is left to the container,
            // which manifests any IEnumerable<T> at run time as upstream does.
            if (!IsNameableFromGeneratedCode(named))
            {
                return;
            }

            var sequenceDisplay = named.ToDisplayString(TypeFormat);
            sequences[sequenceDisplay + "|" + serviceKeyExpression] = new GeneratedSequenceModel(
                sequenceDisplay,
                named.TypeArguments[0].ToDisplayString(TypeFormat),
                serviceKeyExpression);
            if (named.TypeArguments[0] is not INamedTypeSymbol elementType)
            {
                return;
            }

            named = elementType;
        }

        if (!named.IsGenericType || named.IsUnboundGenericType || GenericTypeShape.ContainsTypeParameter(named))
        {
            return;
        }

        if (!IsNameableFromGeneratedCode(named))
        {
            return;
        }

        var request = new ClosedGenericRequestInput(named, serviceKeyExpression);
        requests[ClosedRequestKey(request)] = request;
    }

    // Generated code sits at namespace level in the program's assembly, so it can name a type only when the type and
    // every type enclosing it are public or internal, and so are its type arguments.
    private static bool IsNameableFromGeneratedCode(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => IsNameableFromGeneratedCode(array.ElementType),
        INamedTypeSymbol named => IsDeclaredNameable(named) && named.TypeArguments.All(IsNameableFromGeneratedCode),
        _ => true,
    };

    private static bool IsDeclaredNameable(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
        {
            if (current.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal))
            {
                return false;
            }
        }

        return true;
    }

    private static string? ReadParameterServiceKeyExpression(
        IParameterSymbol parameter,
        string? inheritedServiceKeyExpression)
    {
        var attribute = parameter.GetAttributes().FirstOrDefault(candidate =>
            candidate.AttributeClass?.Name is "FromKeyedServicesAttribute" or "FromKeyedServices");
        if (attribute is null)
        {
            return null;
        }

        if (attribute.ConstructorArguments.Length == 0)
        {
            return inheritedServiceKeyExpression;
        }

        var argument = attribute.ConstructorArguments[0];
        if (argument.IsNull)
        {
            return "null";
        }

        if (argument.Kind == TypedConstantKind.Enum && argument.Type is INamedTypeSymbol enumType)
        {
            return "(" + enumType.ToDisplayString(TypeFormat) + ")" +
                Convert.ToInt64(argument.Value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
        }

        return FormatConstant(argument.Type, argument.Value);
    }

    private static string RegistrationKey(RegistrationSyntaxInput registration) =>
        registration.ServiceType.ToDisplayString(TypeFormat) + "|" +
        registration.ImplementationType.ToDisplayString(TypeFormat) + "|" +
        registration.ServiceKeyExpression;

    private static string OpenRegistrationKey(OpenGenericRegistrationInput registration) =>
        registration.ServiceType.ToDisplayString(TypeFormat) + "|" +
        registration.ImplementationType.ToDisplayString(TypeFormat) + "|" +
        registration.ServiceKeyExpression;

    private static string ClosedRequestKey(ClosedGenericRequestInput request) =>
        request.ServiceType.ToDisplayString(TypeFormat) + "|" + request.ServiceKeyExpression;
}
