// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;

namespace NetWasm.Microsoft.Extensions.DependencyInjection.Generator;

/// <summary>
/// A type a generic method names in a registration or a service request, written over the method's own type
/// parameters (<c>!!n</c>) and its declaring type's (<c>!n</c>): <c>IHostedService</c> and <c>!!0</c> for
/// <c>AddHostedService&lt;THostedService&gt;</c>, <c>IOptionsMonitor&lt;!!0&gt;</c> for <c>ValidateOnStart&lt;TOptions&gt;</c>.
/// </summary>
internal abstract class TypePattern
{
    private TypePattern()
    {
    }

    /// <summary>The method's type parameter, or its declaring type's, by ordinal.</summary>
    internal sealed class Parameter(bool ofMethod, int ordinal) : TypePattern
    {
        internal bool OfMethod { get; } = ofMethod;

        internal int Ordinal { get; } = ordinal;
    }

    /// <summary>A closed type (no arguments), or a generic definition with a pattern for each type argument.</summary>
    internal sealed class Named(INamedTypeSymbol type, ImmutableArray<TypePattern> arguments) : TypePattern
    {
        internal INamedTypeSymbol Type { get; } = type;

        internal ImmutableArray<TypePattern> Arguments { get; } = arguments;
    }
}

/// <summary>Reads, closes and writes type patterns.</summary>
internal static class TypePatterns
{
    /// <summary>The pattern of <paramref name="type"/> over <paramref name="method"/>'s type parameters and its declaring
    /// type's, or null when the type uses a shape a pattern cannot express (another method's or an enclosing type's
    /// type parameter, an array, a pointer, a type nested in a generic type).</summary>
    internal static TypePattern? Read(ITypeSymbol type, IMethodSymbol method)
    {
        switch (type)
        {
            case ITypeParameterSymbol parameter:
                if (parameter.TypeParameterKind == TypeParameterKind.Method &&
                    SymbolEqualityComparer.Default.Equals(parameter.DeclaringMethod?.OriginalDefinition, method.OriginalDefinition))
                {
                    return new TypePattern.Parameter(ofMethod: true, parameter.Ordinal);
                }

                return parameter.TypeParameterKind == TypeParameterKind.Type &&
                    SymbolEqualityComparer.Default.Equals(parameter.DeclaringType?.OriginalDefinition, method.ContainingType.OriginalDefinition)
                    ? new TypePattern.Parameter(ofMethod: false, parameter.Ordinal)
                    : null;
            case INamedTypeSymbol named when !GenericTypeShape.ContainsTypeParameter(named):
                return new TypePattern.Named(named, ImmutableArray<TypePattern>.Empty);
            case INamedTypeSymbol named when named.ContainingType is null || !named.ContainingType.IsGenericType:
                var arguments = ImmutableArray.CreateBuilder<TypePattern>(named.TypeArguments.Length);
                foreach (var argument in named.TypeArguments)
                {
                    var pattern = Read(argument, method);
                    if (pattern is null)
                    {
                        return null;
                    }

                    arguments.Add(pattern);
                }

                return new TypePattern.Named(named.OriginalDefinition, arguments.MoveToImmutable());
            default:
                return null;
        }
    }

    /// <summary>The pattern with a call's method and type arguments put in, or null when an ordinal is out of range.</summary>
    internal static ITypeSymbol? Close(
        TypePattern pattern,
        ImmutableArray<ITypeSymbol> methodArguments,
        ImmutableArray<ITypeSymbol> typeArguments)
    {
        switch (pattern)
        {
            case TypePattern.Parameter parameter:
                var arguments = parameter.OfMethod ? methodArguments : typeArguments;
                return parameter.Ordinal < arguments.Length ? arguments[parameter.Ordinal] : null;
            case TypePattern.Named named when named.Arguments.IsEmpty:
                return named.Type;
            case TypePattern.Named named:
                var closed = new ITypeSymbol[named.Arguments.Length];
                for (var index = 0; index < closed.Length; index++)
                {
                    var argument = Close(named.Arguments[index], methodArguments, typeArguments);
                    if (argument is null)
                    {
                        return null;
                    }

                    closed[index] = argument;
                }

                return named.Type.Construct(closed);
            default:
                return null;
        }
    }

    /// <summary>Writes the pattern as text whose named types are indexes into <paramref name="types"/>.</summary>
    internal static string Write(TypePattern pattern, List<INamedTypeSymbol> types)
    {
        var builder = new StringBuilder();
        Write(pattern, types, builder);
        return builder.ToString();
    }

    /// <summary>Reads the text <see cref="Write(TypePattern, List{INamedTypeSymbol})"/> writes, or null when it is malformed.</summary>
    internal static TypePattern? Parse(string text, ImmutableArray<INamedTypeSymbol> types)
    {
        var position = 0;
        var pattern = Parse(text, types, ref position);
        return pattern is not null && position == text.Length ? pattern : null;
    }

    /// <summary>The pattern with named types fully qualified, for identities and messages.</summary>
    internal static string Display(TypePattern pattern) => pattern switch
    {
        TypePattern.Parameter parameter => (parameter.OfMethod ? "!!" : "!") + parameter.Ordinal.ToString(CultureInfo.InvariantCulture),
        TypePattern.Named named when named.Arguments.IsEmpty => named.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
        TypePattern.Named named => named.Type.ConstructUnboundGenericType().ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) +
            "[" + string.Join(",", named.Arguments.Select(Display)) + "]",
        _ => "?",
    };

    /// <summary>Whether every named type in the pattern can be written in a typeof(...) in this assembly.</summary>
    internal static bool IsWritable(TypePattern pattern, Compilation compilation) => pattern switch
    {
        TypePattern.Parameter => true,
        TypePattern.Named named => compilation.IsSymbolAccessibleWithin(named.Type, compilation.Assembly) &&
            named.Arguments.All(argument => IsWritable(argument, compilation)),
        _ => false,
    };

    private static void Write(TypePattern pattern, List<INamedTypeSymbol> types, StringBuilder builder)
    {
        switch (pattern)
        {
            case TypePattern.Parameter parameter:
                builder.Append(parameter.OfMethod ? "!!" : "!").Append(parameter.Ordinal.ToString(CultureInfo.InvariantCulture));
                return;
            case TypePattern.Named named:
                var index = types.FindIndex(type => SymbolEqualityComparer.Default.Equals(type, named.Type));
                if (index < 0)
                {
                    index = types.Count;
                    types.Add(named.Type);
                }

                builder.Append('#').Append(index.ToString(CultureInfo.InvariantCulture));
                if (!named.Arguments.IsEmpty)
                {
                    builder.Append('[');
                    for (var argument = 0; argument < named.Arguments.Length; argument++)
                    {
                        if (argument != 0)
                        {
                            builder.Append(',');
                        }

                        Write(named.Arguments[argument], types, builder);
                    }

                    builder.Append(']');
                }

                return;
        }
    }

    private static TypePattern? Parse(string text, ImmutableArray<INamedTypeSymbol> types, ref int position)
    {
        if (position < text.Length && text[position] == '!')
        {
            var ofMethod = position + 1 < text.Length && text[position + 1] == '!';
            position += ofMethod ? 2 : 1;
            var ordinal = ReadNumber(text, ref position);
            return ordinal is null ? null : new TypePattern.Parameter(ofMethod, ordinal.Value);
        }

        if (position >= text.Length || text[position] != '#')
        {
            return null;
        }

        position++;
        var index = ReadNumber(text, ref position);
        if (index is null || index.Value >= types.Length)
        {
            return null;
        }

        var type = types[index.Value];
        if (position >= text.Length || text[position] != '[')
        {
            return new TypePattern.Named(type, ImmutableArray<TypePattern>.Empty);
        }

        position++;
        var arguments = ImmutableArray.CreateBuilder<TypePattern>();
        while (true)
        {
            var argument = Parse(text, types, ref position);
            if (argument is null)
            {
                return null;
            }

            arguments.Add(argument);
            if (position < text.Length && text[position] == ',')
            {
                position++;
                continue;
            }

            if (position < text.Length && text[position] == ']')
            {
                position++;
                break;
            }

            return null;
        }

        return arguments.Count == type.Arity ? new TypePattern.Named(type, arguments.ToImmutable()) : null;
    }

    private static int? ReadNumber(string text, ref int position)
    {
        var start = position;
        while (position < text.Length && char.IsDigit(text[position]))
        {
            position++;
        }

        return position > start ? int.Parse(text.Substring(start, position - start), CultureInfo.InvariantCulture) : null;
    }
}

internal enum GenericMethodFactKind
{
    Registration,
    Request,
}

/// <summary>
/// What a generic method registers or requests for its type arguments: a registration whose implementation is one of
/// them (<c>AddHostedService&lt;T&gt;</c> registers <c>IHostedService</c> as <c>T</c>), or a request of a type built from
/// them (<c>ValidateOnStart&lt;TOptions&gt;</c> requests <c>IOptionsMonitor&lt;TOptions&gt;</c>). A call with closed type
/// arguments closes it; a call from another generic method passing its own type parameters makes it that method's fact.
/// <see cref="Unsupported"/> names a shape no call can close, reported where a call needs it.
/// </summary>
internal sealed record GenericMethodFact(
    string Method,
    string MethodDisplay,
    GenericMethodFactKind Kind,
    TypePattern? Service,
    TypePattern? Implementation,
    string? Lifetime,
    string? ServiceKeyExpression,
    string? Unsupported)
{
    internal string Identity =>
        Method + "|" + Kind + "|" + (Service is null ? string.Empty : TypePatterns.Display(Service)) + "|" +
        (Implementation is null ? string.Empty : TypePatterns.Display(Implementation)) + "|" + Lifetime + "|" +
        ServiceKeyExpression + "|" + Unsupported;

    /// <summary>The method's name as a call writes it, from its declaration id: <c>M:Space.Type.Name``1(...)</c>.</summary>
    internal string MethodName
    {
        get
        {
            var signature = Method.IndexOf('(');
            var qualified = signature < 0 ? Method : Method.Substring(0, signature);
            var name = qualified.Substring(qualified.LastIndexOf('.') + 1);
            var arity = name.IndexOf('`');
            return arity < 0 ? name : name.Substring(0, arity);
        }
    }

    /// <summary>The fact for a registration or request inside <paramref name="method"/>, or its unsupported form.</summary>
    internal static GenericMethodFact For(
        IMethodSymbol method,
        GenericMethodFactKind kind,
        ITypeSymbol service,
        ITypeSymbol? implementation,
        string? lifetime,
        string? serviceKeyExpression)
    {
        var definition = method.OriginalDefinition;
        var id = DeclarationId(definition);
        var display = definition.ToDisplayString();
        var servicePattern = TypePatterns.Read(service, definition);
        var implementationPattern = implementation is null ? null : TypePatterns.Read(implementation, definition);
        string? unsupported = null;
        if (servicePattern is null || (implementation is not null && implementationPattern is null))
        {
            unsupported = $"names {(implementation is null ? service : implementation).ToDisplayString()}, which uses a type " +
                "parameter of another method or an enclosing type, an array or a pointer";
        }
        else if (implementationPattern is TypePattern.Named { Arguments.IsEmpty: false })
        {
            // A generic implementation over the method's type parameters would need its activation compiled where the
            // implementation is declared, for each closing; only an implementation that is a type argument itself, or a
            // closed type, is activated where the call closes it.
            unsupported = $"registers {implementation!.ToDisplayString()}, a generic type over its type parameters, as " +
                service.ToDisplayString();
        }

        return unsupported is null
            ? new GenericMethodFact(id, display, kind, servicePattern, implementationPattern, lifetime, serviceKeyExpression, null)
            : new GenericMethodFact(id, display, kind, null, null, lifetime, serviceKeyExpression, unsupported);
    }

    internal static string DeclarationId(IMethodSymbol method) =>
        DocumentationCommentId.CreateDeclarationId(method.OriginalDefinition) ?? method.OriginalDefinition.ToDisplayString();
}

/// <summary>A call of a generic method or of a member of a generic type, with the type arguments it passes.</summary>
internal sealed record GenericMethodCallSite(
    string Target,
    string TargetDisplay,
    ImmutableArray<ITypeSymbol> MethodArguments,
    ImmutableArray<ITypeSymbol> TypeArguments,
    IMethodSymbol? Enclosing,
    Location Location);

/// <summary>The registrations and requests the calls in a compilation close, and the facts its own methods publish.</summary>
internal sealed record GenericMethodFactResolution(
    IReadOnlyList<(INamedTypeSymbol Service, INamedTypeSymbol Implementation, string Lifetime, string? ServiceKeyExpression)> Registrations,
    IReadOnlyList<(ITypeSymbol Service, string? ServiceKeyExpression)> Requests,
    IReadOnlyList<GenericMethodFact> Published);

internal interface IGenericMethodFactResolver
{
    GenericMethodFactResolution Resolve(
        IReadOnlyList<GenericMethodFact> local,
        IReadOnlyList<GenericMethodFact> referenced,
        IReadOnlyList<GenericMethodCallSite> callSites);
}

/// <summary>
/// Follows generic-method facts through the compilation's calls. Calls are indexed by the method they call once; each
/// fact a method gains is applied to that method's calls once, so the work is linear in calls times facts per method.
/// </summary>
internal sealed class GenericMethodFactResolver : IGenericMethodFactResolver
{
    public GenericMethodFactResolution Resolve(
        IReadOnlyList<GenericMethodFact> local,
        IReadOnlyList<GenericMethodFact> referenced,
        IReadOnlyList<GenericMethodCallSite> callSites)
    {
        Guard.NotNull(local, nameof(local));
        Guard.NotNull(referenced, nameof(referenced));
        Guard.NotNull(callSites, nameof(callSites));
        var callSitesByTarget = new Dictionary<string, List<GenericMethodCallSite>>(StringComparer.Ordinal);
        foreach (var callSite in callSites)
        {
            if (!callSitesByTarget.TryGetValue(callSite.Target, out var list))
            {
                callSitesByTarget[callSite.Target] = list = [];
            }

            list.Add(callSite);
        }

        var known = new HashSet<string>(StringComparer.Ordinal);
        var published = new Dictionary<string, GenericMethodFact>(StringComparer.Ordinal);
        var registrations = new List<(INamedTypeSymbol, INamedTypeSymbol, string, string?)>();
        var requests = new List<(ITypeSymbol, string?)>();
        var work = new Queue<GenericMethodFact>();

        void Add(GenericMethodFact fact, bool isLocal)
        {
            if (known.Add(fact.Identity))
            {
                work.Enqueue(fact);
            }

            if (isLocal)
            {
                published[fact.Identity] = fact;
            }
        }

        foreach (var fact in referenced)
        {
            Add(fact, isLocal: false);
        }

        foreach (var fact in local)
        {
            Add(fact, isLocal: true);
        }

        while (work.Count != 0)
        {
            var fact = work.Dequeue();
            if (!callSitesByTarget.TryGetValue(fact.Method, out var sites))
            {
                continue;
            }

            foreach (var site in sites)
            {
                Apply(fact, site);
            }
        }

        return new GenericMethodFactResolution(
            registrations,
            requests,
            published.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value).ToArray());

        void Apply(GenericMethodFact fact, GenericMethodCallSite site)
        {
            var passesTypeParameters = site.MethodArguments.Any(GenericTypeShape.ContainsTypeParameter) ||
                site.TypeArguments.Any(GenericTypeShape.ContainsTypeParameter);
            if (fact.Unsupported is not null)
            {
                if (passesTypeParameters && site.Enclosing is not null)
                {
                    // The reason keeps naming the method that has the shape, so helpers that call each other share one
                    // fact per method instead of a growing chain.
                    Add(fact with
                    {
                        Method = GenericMethodFact.DeclarationId(site.Enclosing),
                        MethodDisplay = site.Enclosing.OriginalDefinition.ToDisplayString(),
                        Unsupported = fact.Unsupported.StartsWith("calls ", StringComparison.Ordinal)
                            ? fact.Unsupported
                            : $"calls {fact.MethodDisplay}, which {fact.Unsupported}",
                    }, isLocal: true);
                    return;
                }

                throw Unclosable(site, $"{fact.MethodDisplay} {fact.Unsupported}");
            }

            var service = TypePatterns.Close(fact.Service!, site.MethodArguments, site.TypeArguments);
            var implementation = fact.Implementation is null
                ? null
                : TypePatterns.Close(fact.Implementation, site.MethodArguments, site.TypeArguments);
            if (service is null || (fact.Implementation is not null && implementation is null))
            {
                throw Unclosable(site, $"{fact.MethodDisplay}'s published registration does not match its type parameters");
            }

            if (GenericTypeShape.ContainsTypeParameter(service) ||
                (implementation is not null && GenericTypeShape.ContainsTypeParameter(implementation)))
            {
                if (site.Enclosing is null)
                {
                    throw Unclosable(site, $"the call of {fact.MethodDisplay} passes type parameters of a member the generator cannot follow");
                }

                // A generic method that calls itself with a bigger type argument (M<T> calling M<List<T>>) would grow
                // its patterns without end; such a closure is reported instead of followed.
                if (Depth(service) > MaximumPatternDepth || (implementation is not null && Depth(implementation) > MaximumPatternDepth))
                {
                    throw Unclosable(site, $"the type arguments {fact.MethodDisplay} is called with grow on every call");
                }

                Add(GenericMethodFact.For(site.Enclosing, fact.Kind, service, implementation, fact.Lifetime, fact.ServiceKeyExpression), isLocal: true);
                return;
            }

            if (fact.Kind == GenericMethodFactKind.Request)
            {
                requests.Add((service, fact.ServiceKeyExpression));
                return;
            }

            if (service is not INamedTypeSymbol namedService || implementation is not INamedTypeSymbol namedImplementation)
            {
                throw Unclosable(site, $"{fact.MethodDisplay} registers {implementation} as {service}, which are not named types");
            }

            registrations.Add((namedService, namedImplementation, fact.Lifetime ?? "Transient", fact.ServiceKeyExpression));
        }
    }

    private const int MaximumPatternDepth = 16;

    private static int Depth(ITypeSymbol type) => type switch
    {
        INamedTypeSymbol named when named.TypeArguments.Length != 0 => 1 + named.TypeArguments.Max(Depth),
        IArrayTypeSymbol array => 1 + Depth(array.ElementType),
        _ => 1,
    };

    private static GeneratorDiagnosticException Unclosable(GenericMethodCallSite site, string reason) =>
        new("NWDI021", $"The call of {site.TargetDisplay} at '{site.Location.GetLineSpan()}' cannot be activated by generated code: {reason}.");
}
