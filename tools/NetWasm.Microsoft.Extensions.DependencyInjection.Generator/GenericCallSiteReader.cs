// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using NetWasm.Extensions.Generators;

namespace NetWasm.Microsoft.Extensions.DependencyInjection.Generator;

internal interface IGenericCallSiteReader
{
    /// <summary>The calls that can close one of the facts, or pass one on to the method that makes the call, in the
    /// order of <paramref name="invocations"/>.</summary>
    IReadOnlyList<GenericMethodCallSite> Read(
        Compilation compilation,
        ImmutableArray<InvocationExpressionSyntax> invocations,
        IReadOnlyList<GenericMethodFact> facts);
}

/// <summary>
/// Reads the calls of generic methods that facts are known about. It starts from the names of the facts' methods, and
/// follows the methods that pass their own type parameters on to one of them. A call of any other name is never bound,
/// and no call is bound twice.
/// </summary>
internal sealed class GenericCallSiteReader : IGenericCallSiteReader
{
    private readonly IInvocationNameReader _nameReader;
    private readonly IEnclosingMethodReader _enclosingMethodReader;

    internal GenericCallSiteReader(IInvocationNameReader nameReader, IEnclosingMethodReader enclosingMethodReader)
    {
        _nameReader = nameReader ?? throw new ArgumentNullException(nameof(nameReader));
        _enclosingMethodReader = enclosingMethodReader ?? throw new ArgumentNullException(nameof(enclosingMethodReader));
    }

    public IReadOnlyList<GenericMethodCallSite> Read(
        Compilation compilation,
        ImmutableArray<InvocationExpressionSyntax> invocations,
        IReadOnlyList<GenericMethodFact> facts)
    {
        Guard.NotNull(compilation, nameof(compilation));
        Guard.NotNull(facts, nameof(facts));
        if (facts.Count == 0)
        {
            return [];
        }

        // A call that writes no name (of a delegate another call returned) can't be a call of a fact's method.
        var positions = Enumerable.Range(0, invocations.Length)
            .Select(position => (Position: position, Name: _nameReader.Read(invocations[position])))
            .Where(call => call.Name is not null)
            .ToLookup(call => call.Name!, call => call.Position, StringComparer.Ordinal);
        var models = new Dictionary<SyntaxTree, SemanticModel>();
        var callSites = new SortedDictionary<int, GenericMethodCallSite>();
        var known = new HashSet<string>(facts.Select(fact => fact.MethodName), StringComparer.Ordinal);
        var work = new Queue<string>(known);
        while (work.Count != 0)
        {
            foreach (var position in positions[work.Dequeue()])
            {
                var syntax = invocations[position];
                if (!models.TryGetValue(syntax.SyntaxTree, out var model))
                {
                    models[syntax.SyntaxTree] = model = compilation.GetSemanticModel(syntax.SyntaxTree);
                }

                if (ReadCallSite(model, syntax) is not { } callSite)
                {
                    continue;
                }

                callSites[position] = callSite;
                if (PassesTypeParameters(callSite) && callSite.Enclosing is { } enclosing && known.Add(enclosing.Name))
                {
                    work.Enqueue(enclosing.Name);
                }
            }
        }

        return callSites.Values.ToArray();
    }

    // Only such a call makes the fact one of the calling method's too.
    private static bool PassesTypeParameters(GenericMethodCallSite callSite) =>
        callSite.MethodArguments.Any(GenericTypeShape.ContainsTypeParameter) ||
        callSite.TypeArguments.Any(GenericTypeShape.ContainsTypeParameter);

    // A call of a generic method, or of a member of a generic type, with the type arguments it passes.
    private GenericMethodCallSite? ReadCallSite(SemanticModel model, InvocationExpressionSyntax syntax)
    {
        if (model.GetOperation(syntax) is not IInvocationOperation invocation)
        {
            return null;
        }

        var called = invocation.TargetMethod.ReducedFrom is null
            ? invocation.TargetMethod
            : invocation.TargetMethod.GetConstructedReducedFrom() ?? invocation.TargetMethod;
        if (!called.IsGenericMethod && !called.ContainingType.IsGenericType)
        {
            return null;
        }

        return new GenericMethodCallSite(
            GenericMethodFact.DeclarationId(called),
            called.OriginalDefinition.ToDisplayString(),
            called.TypeArguments,
            called.ContainingType.TypeArguments,
            _enclosingMethodReader.Read(invocation),
            syntax.GetLocation());
    }
}
