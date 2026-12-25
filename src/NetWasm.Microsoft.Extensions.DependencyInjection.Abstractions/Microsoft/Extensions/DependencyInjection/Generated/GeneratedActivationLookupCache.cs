// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Threading;

namespace Microsoft.Extensions.DependencyInjection.Generated;

/// <summary>
/// Builds the lookup when it is first read after a registration, so a program that registers its assemblies one by one
/// builds it once.
/// </summary>
internal sealed class GeneratedActivationLookupCache
{
    private readonly GeneratedActivationCatalog _catalog;
    private readonly IGeneratedActivationInitializer _initializer;
    private readonly object _gate = new();
    private GeneratedActivationLookup? _lookup;

    internal GeneratedActivationLookupCache(GeneratedActivationCatalog catalog, IGeneratedActivationInitializer initializer)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _initializer = initializer ?? throw new ArgumentNullException(nameof(initializer));
    }

    internal void Register(
        IReadOnlyList<GeneratedActivationDefinition> activations,
        IReadOnlyList<GeneratedSequenceDefinition> sequences)
    {
        lock (_gate)
        {
            _catalog.Add(activations, sequences);
            Volatile.Write(ref _lookup, null);
        }
    }

    internal GeneratedActivationLookup Read()
    {
        if (Volatile.Read(ref _lookup) is GeneratedActivationLookup lookup)
        {
            return lookup;
        }

        lock (_gate)
        {
            lookup = _lookup ?? _initializer.Initialize(_catalog.Activations, _catalog.Sequences);
            Volatile.Write(ref _lookup, lookup);
            return lookup;
        }
    }
}
