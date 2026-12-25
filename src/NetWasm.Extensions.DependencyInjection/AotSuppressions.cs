// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Diagnostics.CodeAnalysis;

// What the .NET build's trimming and Native AOT analysis cannot see. NetWasm's build has no such analysis, so the port's
// sources carry no attributes for it.
[assembly: UnconditionalSuppressMessage(
    "ReflectionAnalysis", "IL2067:UnrecognizedReflectionPattern",
    Scope = "member",
    Target = "M:NetWasm.Extensions.DependencyInjection.Generated.GeneratedServiceDescriptor.#ctor(System.Type,System.Object,System.Type,NetWasm.Extensions.DependencyInjection.ServiceLifetime,NetWasm.Extensions.DependencyInjection.Generated.GeneratedActivationDescriptor)",
    Justification = "The descriptor's activation calls the constructor in generated code; nothing looks it up from the type.")]
[assembly: UnconditionalSuppressMessage(
    "AotAnalysis", "IL3050:RequiresDynamicCode",
    Scope = "member",
    Target = "M:NetWasm.Extensions.DependencyInjection.ServiceLookup.CallSiteFactory.CreateArray(System.Type,System.Collections.Generic.IReadOnlyList{System.Object})",
    Justification = "The element type is never a value type: ServiceProvider.VerifyAotCompatibility is always true, and the caller then refuses one.")]
