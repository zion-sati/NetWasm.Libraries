// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;

namespace Microsoft.Extensions.DependencyInjection.Generated;

/// <summary>Provides the closed, source-generated metadata snapshot for this application.</summary>
internal static partial class GeneratedActivationMetadataSource
{
    private static readonly GeneratedActivationLookupCache Cache = CreateCache();

    internal static GeneratedActivationLookup Lookup => Cache.Read();

    internal static void Register(
        IReadOnlyList<GeneratedActivationDefinition> activations,
        IReadOnlyList<GeneratedSequenceDefinition> sequences) =>
        Cache.Register(activations, sequences);

    private static GeneratedActivationLookupCache CreateCache()
    {
        var activations = new List<GeneratedActivationDefinition>();
        var sequences = new List<GeneratedSequenceDefinition>();
        Populate(activations, sequences);
        var cache = new GeneratedActivationLookupCache(
            new GeneratedActivationCatalog(StringComparer.Ordinal),
            new GeneratedActivationInitializer(new GeneratedActivationLookupBuilder()));
        cache.Register(activations, sequences);
        return cache;
    }

    static partial void Populate(
        List<GeneratedActivationDefinition> activations,
        List<GeneratedSequenceDefinition> sequences);
}
