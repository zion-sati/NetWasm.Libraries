// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

namespace NetWasm.Microsoft.Extensions.DependencyInjection.Generator;

internal interface IDependencyInjectionCallNamePolicy
{
    /// <summary>Whether a method of this name can register, request or activate a service.</summary>
    bool Matches(string name);
}

/// <summary>The names of the dependency injection methods the generator reads, in either library family.</summary>
internal sealed class DependencyInjectionCallNamePolicy : IDependencyInjectionCallNamePolicy
{
    public bool Matches(string name)
    {
        Guard.NotNull(name, nameof(name));
        return name is
                "Describe" or "DescribeKeyed" or
                "AddHttpClient" or "AddTypedClient" or "AddHttpMessageHandler" or "ConfigurePrimaryHttpMessageHandler" or
                "GetService" or "GetRequiredService" or "GetServices" or
                "GetKeyedService" or "GetRequiredKeyedService" or "GetKeyedServices" or
                "CreateInstance" or "GetServiceOrCreateInstance" or "CreateFactory" ||
            name.EndsWith("Singleton", StringComparison.Ordinal) ||
            name.EndsWith("Scoped", StringComparison.Ordinal) ||
            name.EndsWith("Transient", StringComparison.Ordinal);
    }
}
