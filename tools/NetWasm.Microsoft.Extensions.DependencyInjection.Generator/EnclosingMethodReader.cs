// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using Microsoft.CodeAnalysis;

namespace NetWasm.Microsoft.Extensions.DependencyInjection.Generator;

internal interface IEnclosingMethodReader
{
    /// <summary>The method whose body holds the operation, or null when a method's body doesn't hold it.</summary>
    IMethodSymbol? Read(IOperation operation);
}

/// <summary>Finds the declared method around an operation, through any lambdas and local functions between them.</summary>
internal sealed class EnclosingMethodReader : IEnclosingMethodReader
{
    public IMethodSymbol? Read(IOperation operation)
    {
        Guard.NotNull(operation, nameof(operation));
        var symbol = operation.SemanticModel?.GetEnclosingSymbol(operation.Syntax.SpanStart);
        while (symbol is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction })
        {
            symbol = symbol.ContainingSymbol;
        }

        return symbol as IMethodSymbol;
    }
}
