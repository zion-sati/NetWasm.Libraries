// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace NetWasm.Extensions.Generators;

internal interface IInvocationNameReader
{
    /// <summary>The name of the method the source writes in a call, or null when the call names none.</summary>
    string? Read(InvocationExpressionSyntax invocation);
}

/// <summary>
/// Reads a called method's name from the source alone. Binding a call costs far more, and most calls in a program have
/// nothing to do with a generator, so a generator reads the name first.
/// </summary>
internal sealed class InvocationNameReader : IInvocationNameReader
{
    public string? Read(InvocationExpressionSyntax invocation)
    {
        if (invocation is null)
        {
            throw new ArgumentNullException(nameof(invocation));
        }

        var called = invocation.Expression;
        while (true)
        {
            // (Get().GetService)(...) and provider.GetService!(...) call the method inside.
            if (called is ParenthesizedExpressionSyntax parenthesized)
            {
                called = parenthesized.Expression;
            }
            else if (called is PostfixUnaryExpressionSyntax suppression)
            {
                called = suppression.Operand;
            }
            else
            {
                break;
            }
        }

        return called switch
        {
            SimpleNameSyntax name => name.Identifier.ValueText,
            MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
            MemberBindingExpressionSyntax member => member.Name.Identifier.ValueText,
            _ => null,
        };
    }
}
