// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

namespace NetWasm.Microsoft.Extensions.DependencyInjection.Generator;

/// <inheritdoc cref="IOpenGenericServiceKeyPolicy"/>
internal sealed class OpenGenericServiceKeyPolicy : IOpenGenericServiceKeyPolicy
{
    private readonly DependencyInjectionNames _names;

    internal OpenGenericServiceKeyPolicy(DependencyInjectionNames names)
    {
        _names = names ?? throw new ArgumentNullException(nameof(names));
    }

    public bool Matches(string? templateKey, string? requestKey)
    {
        if (requestKey == _names.AnyKeyExpression)
        {
            return templateKey is not null;
        }

        return string.Equals(templateKey, requestKey, StringComparison.Ordinal) ||
            (templateKey == _names.AnyKeyExpression && requestKey is not null);
    }
}
