// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

namespace NetWasm.Microsoft.Extensions.DependencyInjection.Generator;

internal interface IGeneratedCatalogRegistrationEmitter
{
    string Emit();
}

/// <summary>Emits the ordinary module initializer that publishes one immutable assembly catalog.</summary>
internal sealed class GeneratedCatalogRegistrationEmitter : IGeneratedCatalogRegistrationEmitter
{
    private readonly DependencyInjectionNames _names;

    internal GeneratedCatalogRegistrationEmitter(DependencyInjectionNames names)
    {
        _names = names ?? throw new ArgumentNullException(nameof(names));
    }

    public string Emit() =>
        $$"""
        #nullable enable
        namespace Generated;
        internal static class NetWasmGeneratedActivationCatalogRegistration
        {
            [global::System.Runtime.CompilerServices.ModuleInitializer]
            internal static void Register()
            {
                {{_names.ActivationRegistryExpression}}.Register(
                    GeneratedActivationManifestSource.Manifest);
            }
        }
        """.Replace("\r\n", "\n").Replace("\r", "\n");
}
