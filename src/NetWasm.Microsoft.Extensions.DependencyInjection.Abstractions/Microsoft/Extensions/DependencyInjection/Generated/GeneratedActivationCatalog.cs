// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;

namespace Microsoft.Extensions.DependencyInjection.Generated;

/// <summary>Holds each registered activation and sequence once, the first of an identity winning.</summary>
internal sealed class GeneratedActivationCatalog
{
    private readonly List<GeneratedActivationDefinition> _activations = new();
    private readonly List<GeneratedSequenceDefinition> _sequences = new();
    private readonly HashSet<string> _identities;
    private readonly HashSet<GeneratedSequenceKey> _sequenceKeys = new();

    internal GeneratedActivationCatalog(IEqualityComparer<string> identityComparer)
    {
        ArgumentNullException.ThrowIfNull(identityComparer);
        _identities = new HashSet<string>(identityComparer);
    }

    internal IReadOnlyList<GeneratedActivationDefinition> Activations => _activations;

    internal IReadOnlyList<GeneratedSequenceDefinition> Sequences => _sequences;

    internal void Add(
        IReadOnlyList<GeneratedActivationDefinition> activations,
        IReadOnlyList<GeneratedSequenceDefinition> sequences)
    {
        ArgumentNullException.ThrowIfNull(activations);
        ArgumentNullException.ThrowIfNull(sequences);
        for (var index = 0; index < activations.Count; index++)
        {
            if (_identities.Add(activations[index].Identity))
            {
                _activations.Add(activations[index]);
            }
        }

        for (var index = 0; index < sequences.Count; index++)
        {
            var sequence = sequences[index];
            if (_sequenceKeys.Add(new GeneratedSequenceKey(sequence.SequenceType, sequence.ServiceKey)))
            {
                _sequences.Add(sequence);
            }
        }
    }
}
