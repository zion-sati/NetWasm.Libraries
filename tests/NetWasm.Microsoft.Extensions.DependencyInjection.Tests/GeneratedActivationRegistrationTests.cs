// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

extern alias netwasmTarget;

using System;
using System.Collections.Generic;
using System.Linq;
using GeneratedActivationCatalog = netwasmTarget::Microsoft.Extensions.DependencyInjection.Generated.GeneratedActivationCatalog;
using GeneratedActivationDefinition = netwasmTarget::Microsoft.Extensions.DependencyInjection.Generated.GeneratedActivationDefinition;
using GeneratedActivationDescriptor = netwasmTarget::Microsoft.Extensions.DependencyInjection.Generated.GeneratedActivationDescriptor;
using GeneratedActivationInitializer = netwasmTarget::Microsoft.Extensions.DependencyInjection.Generated.GeneratedActivationInitializer;
using GeneratedActivationLookup = netwasmTarget::Microsoft.Extensions.DependencyInjection.Generated.GeneratedActivationLookup;
using GeneratedActivationLookupBuilder = netwasmTarget::Microsoft.Extensions.DependencyInjection.Generated.GeneratedActivationLookupBuilder;
using GeneratedActivationLookupCache = netwasmTarget::Microsoft.Extensions.DependencyInjection.Generated.GeneratedActivationLookupCache;
using GeneratedActivationManifest = netwasmTarget::Microsoft.Extensions.DependencyInjection.Generated.GeneratedActivationManifest;
using GeneratedActivationRegistry = netwasmTarget::Microsoft.Extensions.DependencyInjection.Generated.GeneratedActivationRegistry;
using GeneratedSequenceDefinition = netwasmTarget::Microsoft.Extensions.DependencyInjection.Generated.GeneratedSequenceDefinition;
using GeneratedSequenceDescriptor = netwasmTarget::Microsoft.Extensions.DependencyInjection.Generated.GeneratedSequenceDescriptor;
using IGeneratedActivationLookupBuilder = netwasmTarget::Microsoft.Extensions.DependencyInjection.Generated.IGeneratedActivationLookupBuilder;

namespace NetWasm.Microsoft.Extensions.DependencyInjection.Tests;

// A program registers the activations of each of its assemblies as it starts, so that work has to grow with their number
// alone: these tests count it.
[Collection(ProcessRegistry.Name)]
public sealed class GeneratedActivationRegistrationTests
{
    [Theory]
    [InlineData(1000, 8)]
    [InlineData(4000, 8)]
    [InlineData(4000, 4000)]
    public void EachIdentityIsHashedOnceHoweverManyAreRegistered(int count, int assemblies)
    {
        var comparer = new CountingComparer();
        var catalog = new GeneratedActivationCatalog(comparer);

        foreach (var batch in Enumerable.Range(0, count).Chunk(count / assemblies))
        {
            catalog.Add(batch.Select(index => Definition($"activation {index}")).ToArray(), []);
        }

        Assert.Equal(count, catalog.Activations.Count);
        Assert.Equal(count, comparer.Hashes);
        // Only two identities with one hash code are compared.
        Assert.InRange(comparer.Comparisons, 0, count / 100);
    }

    [Theory]
    [InlineData(1000, 8)]
    [InlineData(4000, 8)]
    [InlineData(4000, 4000)]
    public void EachSequenceIsPublishedOnceHoweverManyAssembliesRegister(int count, int assemblies)
    {
        var counter = new Counter();
        var manifests = Enumerable.Range(0, count)
            .Select(index => new GeneratedSequenceDescriptor(
                typeof(IEnumerable<GeneratedActivationRegistrationTests>), static values => values, new CountedKey(index, counter)))
            .Chunk(count / assemblies)
            .Select(batch => new GeneratedActivationManifest(Array.Empty<GeneratedActivationDescriptor>(), batch))
            .ToArray();

        foreach (var manifest in manifests)
        {
            GeneratedActivationRegistry.Register(manifest);
            GeneratedActivationRegistry.Register(manifest);
        }

        // Once to keep an assembly's last materializer of a sequence, and once to keep the program's first.
        Assert.Equal(2 * count, counter.Hashes);
        Assert.InRange(counter.Comparisons, 0, count / 100);
    }

    [Fact]
    public void TheFirstRegistrationOfAnIdentityOrASequenceStays()
    {
        var catalog = new GeneratedActivationCatalog(StringComparer.Ordinal);
        var first = Definition("same");
        var firstSequence = Sequence("key");

        catalog.Add([first, Definition("same")], [firstSequence, Sequence("key")]);
        catalog.Add([Definition("same"), Definition("other")], [Sequence("key"), Sequence("other key")]);

        Assert.Equal(["same", "other"], catalog.Activations.Select(activation => activation.Identity));
        Assert.Same(first, catalog.Activations[0]);
        Assert.Equal(["key", "other key"], catalog.Sequences.Select(sequence => sequence.ServiceKey));
        Assert.Same(firstSequence, catalog.Sequences[0]);
    }

    [Fact]
    public void TheLookupIsBuiltWhenItIsReadAndNotForEachRegistration()
    {
        var builder = new CountingBuilder();
        var cache = new GeneratedActivationLookupCache(
            new GeneratedActivationCatalog(StringComparer.Ordinal), new GeneratedActivationInitializer(builder));

        for (var index = 0; index < 10; index++)
        {
            cache.Register([Definition($"activation {index}")], []);
        }

        Assert.Equal(0, builder.Builds);
        var lookup = cache.Read();
        Assert.Same(lookup, cache.Read());
        Assert.Equal(1, builder.Builds);
        Assert.Empty(lookup.Sequences);

        cache.Register([], [Sequence("late")]);
        Assert.Single(cache.Read().Sequences);
        Assert.Equal(2, builder.Builds);
    }

    [Fact]
    public void MissingCollaboratorsAndMetadataAreRefused()
    {
        var catalog = new GeneratedActivationCatalog(StringComparer.Ordinal);

        Assert.Throws<ArgumentNullException>(() => new GeneratedActivationCatalog(null!));
        Assert.Throws<ArgumentNullException>(() => catalog.Add(null!, []));
        Assert.Throws<ArgumentNullException>(() => catalog.Add([], null!));
        Assert.Throws<ArgumentNullException>(
            () => new GeneratedActivationLookupCache(null!, new GeneratedActivationInitializer(new CountingBuilder())));
        Assert.Throws<ArgumentNullException>(() => new GeneratedActivationLookupCache(catalog, null!));
    }

    private static GeneratedActivationDefinition Definition(string identity) =>
        new(identity, typeof(object), typeof(object), [], [], isPreferred: false, []);

    private static GeneratedSequenceDefinition Sequence(string key) =>
        new(typeof(IEnumerable<object>), typeof(object), key, static values => values);

    private sealed class Counter
    {
        internal int Hashes { get; set; }

        internal int Comparisons { get; set; }
    }

    private sealed class CountedKey(int value, Counter counter)
    {
        public override int GetHashCode()
        {
            counter.Hashes++;
            return value;
        }

        public override bool Equals(object? obj)
        {
            counter.Comparisons++;
            return ReferenceEquals(this, obj);
        }
    }

    private sealed class CountingComparer : IEqualityComparer<string>
    {
        internal int Hashes { get; private set; }

        internal int Comparisons { get; private set; }

        public bool Equals(string? x, string? y)
        {
            Comparisons++;
            return string.Equals(x, y, StringComparison.Ordinal);
        }

        public int GetHashCode(string obj)
        {
            Hashes++;
            return string.GetHashCode(obj, StringComparison.Ordinal);
        }
    }

    private sealed class CountingBuilder : IGeneratedActivationLookupBuilder
    {
        private readonly GeneratedActivationLookupBuilder _builder = new();

        internal int Builds { get; private set; }

        public GeneratedActivationLookup Build(
            IReadOnlyList<GeneratedActivationDefinition> activations,
            IReadOnlyList<GeneratedSequenceDefinition>? sequences = null)
        {
            Builds++;
            return _builder.Build(activations, sequences);
        }
    }
}

// The registry belongs to the process, and reading its lookup hashes every key again, so nothing else may run while the
// work is counted.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessRegistry
{
    public const string Name = "Process registry";
}
