// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using Microsoft.Extensions.DependencyInjection.Generated;

namespace Microsoft.Extensions.DependencyInjection.ServiceLookup;

/// <summary>
/// Builds and caches the upstream-shaped call-site graph from an immutable descriptor snapshot.
/// Constructor selection is supplied by generated activation metadata.
/// </summary>
internal sealed class CallSiteFactory : IServiceProviderIsService
{
    private readonly ServiceDescriptor[] _descriptors;
    private readonly Dictionary<ServiceIdentifier, ServiceDescriptorCacheItem> _descriptorLookup = new();
    private readonly Dictionary<ServiceCacheKey, ServiceCallSite> _callSiteCache = new();
    private readonly Dictionary<(Type ImplementationType, object? ServiceKey), ServiceDescriptor> _implementationLookup = new();
    private readonly Dictionary<Type, HashSet<Type>> _assignabilityLookup = new();
    private readonly IReadOnlyDictionary<(Type ServiceType, Type ImplementationType, object? ServiceKey), GeneratedActivationDescriptor>
        _generatedActivations = GeneratedActivationRegistry.CaptureActivations();
    private readonly IReadOnlyDictionary<(Type ServiceType, Type ImplementationType, object? ServiceKey), IReadOnlyList<GeneratedActivationDescriptor>>
        _generatedOpenGenericActivations = GeneratedActivationRegistry.CaptureOpenGenericActivations();
    private readonly HashSet<(
        Type ServiceType,
        Type ImplementationType,
        bool IsKeyedService,
        object? ServiceKey)> _generatedOpenGenericRegistrations =
        GeneratedActivationRegistry.CaptureOpenGenericRegistrations();

    internal CallSiteFactory(ICollection<ServiceDescriptor> descriptors)
    {
        var suppliedDescriptors = new ServiceDescriptor[descriptors.Count];
        descriptors.CopyTo(suppliedDescriptors, 0);
        _descriptors = ExpandOpenGenericDescriptors(suppliedDescriptors);
        Populate();
    }

    private ServiceDescriptor[] ExpandOpenGenericDescriptors(ServiceDescriptor[] descriptors)
    {
        var expanded = new List<ServiceDescriptor>(descriptors.Length);
        for (var index = 0; index < descriptors.Length; index++)
        {
            var descriptor = descriptors[index];
            expanded.Add(descriptor);
            var implementationType = descriptor.IsKeyedService
                ? descriptor.KeyedImplementationType
                : descriptor.ImplementationType;
            if (implementationType is not Type implementation ||
                !_generatedOpenGenericActivations.TryGetValue(
                    (descriptor.ServiceType, implementation, descriptor.ServiceKey),
                    out var activations))
            {
                continue;
            }

            for (var activationIndex = 0; activationIndex < activations.Count; activationIndex++)
            {
                var activation = activations[activationIndex];
                expanded.Add(new GeneratedServiceDescriptor(
                    activation.ServiceType,
                    activation.ServiceKey,
                    activation.ImplementationType,
                    descriptor.Lifetime,
                    activation));
            }
        }

        return expanded.ToArray();
    }

    private void Populate()
    {
        for (var index = 0; index < _descriptors.Length; index++)
        {
            var descriptor = _descriptors[index];
            var identifier = descriptor.IsKeyedService
                ? ServiceIdentifier.FromKeyedServiceType(descriptor.ServiceType, descriptor.ServiceKey)
                : ServiceIdentifier.FromServiceType(descriptor.ServiceType);
            _descriptorLookup.TryGetValue(identifier, out var cacheItem);
            cacheItem ??= new ServiceDescriptorCacheItem();
            _descriptorLookup[identifier] = cacheItem.Add(descriptor);

            var implementationType = descriptor.IsKeyedService
                ? descriptor.KeyedImplementationType
                : descriptor.ImplementationType;
            if (implementationType is Type implementation)
            {
                _implementationLookup[(implementation, descriptor.ServiceKey)] = descriptor;
                if (TryGetGeneratedActivation(descriptor, implementation, out var activation))
                {
                    AddAssignableType(implementation, implementation);
                    AddAssignableType(implementation, descriptor.ServiceType);
                    for (var assignableIndex = 0; assignableIndex < activation.AssignableTypes.Count; assignableIndex++)
                    {
                        AddAssignableType(implementationType, activation.AssignableTypes[assignableIndex]);
                    }
                }
            }
        }
    }

    private void AddAssignableType(Type suppliedType, Type expectedType)
    {
        if (!_assignabilityLookup.TryGetValue(suppliedType, out var expectedTypes))
        {
            expectedTypes = new HashSet<Type>();
            _assignabilityLookup[suppliedType] = expectedTypes;
        }

        expectedTypes.Add(expectedType);
    }

    internal void Add(ServiceIdentifier identifier, ServiceCallSite callSite) =>
        _callSiteCache[new ServiceCacheKey(identifier, 0)] = callSite;

    public bool IsService(Type serviceType)
    {
        var identifier = ServiceIdentifier.FromServiceType(serviceType);
        return _descriptorLookup.ContainsKey(identifier) ||
            _callSiteCache.ContainsKey(new ServiceCacheKey(identifier, 0)) ||
            IsEnumerable(serviceType);
    }

    internal bool IsKeyedService(Type serviceType, object serviceKey)
    {
        var identifier = ServiceIdentifier.FromKeyedServiceType(serviceType, serviceKey);
        return TryGetDescriptorItem(identifier, out _) ||
            _callSiteCache.ContainsKey(new ServiceCacheKey(identifier, 0)) ||
            IsEnumerable(serviceType);
    }

    // As upstream, IEnumerable<T> is not registered but is manifested for any T when requested.
    internal static bool IsEnumerable(Type serviceType) =>
        serviceType.IsConstructedGenericType && serviceType.GetGenericTypeDefinition() == typeof(IEnumerable<>);

    internal ServiceCallSite? GetCallSite(ServiceIdentifier serviceIdentifier, CallSiteChain callSiteChain)
    {
        var key = new ServiceCacheKey(serviceIdentifier, 0);
        if (_callSiteCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (!TryGetDescriptorItem(serviceIdentifier, out var descriptorItem))
        {
            var sequenceCallSite = CreateEnumerableCallSite(serviceIdentifier, callSiteChain);
            if (sequenceCallSite is not null)
            {
                _callSiteCache[key] = sequenceCallSite;
            }

            return sequenceCallSite;
        }

        callSiteChain.CheckCircularDependency(serviceIdentifier);
        try
        {
            var descriptor = descriptorItem.Last!;
            var callSite = CreateCallSite(descriptor, serviceIdentifier, callSiteChain);
            _callSiteCache[key] = callSite;
            return callSite;
        }
        finally
        {
            callSiteChain.Remove(serviceIdentifier);
        }
    }

    internal ServiceCallSite? GetCallSite(ServiceDescriptor descriptor, CallSiteChain callSiteChain, bool allowUnresolved = false)
    {
        if (IsGeneratedOpenGenericRegistration(descriptor))
        {
            return null;
        }

        var identifier = descriptor.IsKeyedService
            ? ServiceIdentifier.FromKeyedServiceType(descriptor.ServiceType, descriptor.ServiceKey)
            : ServiceIdentifier.FromServiceType(descriptor.ServiceType);
        if (!_descriptorLookup.TryGetValue(identifier, out var item))
        {
            return null;
        }

        var slot = item.GetSlot(descriptor);
        return CreateCallSite(descriptor, identifier, callSiteChain, slot, allowUnresolved);
    }

    private bool IsGeneratedOpenGenericRegistration(ServiceDescriptor descriptor)
    {
        var implementationType = descriptor.IsKeyedService
            ? descriptor.KeyedImplementationType
            : descriptor.ImplementationType;
        return implementationType is Type implementation &&
            _generatedOpenGenericRegistrations.Contains((
                descriptor.ServiceType,
                implementation,
                descriptor.IsKeyedService,
                descriptor.ServiceKey));
    }

    internal ServiceCallSite? GetCallSiteForImplementation(
        Type implementationType,
        CallSiteChain callSiteChain,
        IReadOnlyList<Type?>? suppliedTypes = null,
        bool allowUnresolved = false,
        string? selectedIdentity = null,
        object? serviceKey = null)
    {
        if (!_implementationLookup.TryGetValue((implementationType, ServiceKey: serviceKey), out var descriptor) &&
            (serviceKey is null || !_implementationLookup.TryGetValue((implementationType, ServiceKey: KeyedService.AnyKey), out descriptor)))
        {
            foreach (var pair in _generatedActivations)
            {
                if (pair.Key.ImplementationType == implementationType && pair.Key.ServiceKey == serviceKey)
                {
                    var activation = pair.Value;
                    var generated = new GeneratedServiceDescriptor(
                        activation.ServiceType,
                        activation.ServiceKey,
                        activation.ImplementationType,
                        ServiceLifetime.Transient,
                        activation);
                    var generatedIdentifier = serviceKey is null
                        ? ServiceIdentifier.FromServiceType(activation.ServiceType)
                        : ServiceIdentifier.FromKeyedServiceType(activation.ServiceType, serviceKey);
                    return CreateCallSite(
                        generated,
                        generatedIdentifier,
                        callSiteChain,
                        0,
                        allowUnresolved,
                        suppliedTypes,
                        selectedIdentity);
                }
            }

            return null;
        }

        var identifier = serviceKey is null
            ? ServiceIdentifier.FromServiceType(descriptor.ServiceType)
            : ServiceIdentifier.FromKeyedServiceType(descriptor.ServiceType, serviceKey);
        if (!TryGetDescriptorItem(identifier, out var item))
        {
            return null;
        }

        return CreateCallSite(
            descriptor,
            identifier,
            callSiteChain,
            item.GetSlot(descriptor),
            allowUnresolved,
            suppliedTypes,
            selectedIdentity);
    }

    private bool TryGetDescriptorItem(ServiceIdentifier serviceIdentifier, out ServiceDescriptorCacheItem descriptorItem)
    {
        if (_descriptorLookup.TryGetValue(serviceIdentifier, out descriptorItem!))
        {
            return true;
        }

        if (serviceIdentifier.IsKeyed &&
            _descriptorLookup.TryGetValue(
                ServiceIdentifier.FromKeyedServiceType(serviceIdentifier.ServiceType, KeyedService.AnyKey),
                out descriptorItem!))
        {
            return true;
        }

        descriptorItem = null!;
        return false;
    }

    private IEnumerableCallSite? CreateEnumerableCallSite(ServiceIdentifier serviceIdentifier, CallSiteChain callSiteChain)
    {
        Type elementType;
        GeneratedEnumerableFactory materialize;
        if (ActivatorUtilities.TryGetGeneratedSequence(serviceIdentifier.ServiceType, serviceIdentifier.ServiceKey, out var sequenceDefinition))
        {
            elementType = sequenceDefinition.ElementType ?? throw new InvalidOperationException(
                $"Generated sequence metadata for '{serviceIdentifier.ServiceType}' is missing its element identity.");
            materialize = sequenceDefinition.Materialize;
        }
        else if (IsEnumerable(serviceIdentifier.ServiceType))
        {
            // A sequence the generator did not see requested (such as one asked for through a generic method, or in
            // another generator's output) is manifested as upstream does: an array of the requested item type.
            elementType = serviceIdentifier.ServiceType.GenericTypeArguments[0];
            if (ServiceProvider.VerifyAotCompatibility && elementType.IsValueType)
            {
                throw new InvalidOperationException(
                    $"Unable to create an Enumerable service of type '{elementType}' because it is a ValueType. Native code to support creating Enumerable services might not be available with native AOT.");
            }

            materialize = values => CreateArray(elementType, values);
        }
        else
        {
            return null;
        }

        callSiteChain.CheckCircularDependency(serviceIdentifier);
        callSiteChain.Add(serviceIdentifier);
        try
        {
            return CreateEnumerableCallSiteCore(serviceIdentifier, elementType, materialize, callSiteChain);
        }
        finally
        {
            callSiteChain.Remove(serviceIdentifier);
        }
    }

    private static Array CreateArray(Type elementType, IReadOnlyList<object?> values)
    {
        var array = Array.CreateInstance(elementType, values.Count);
        for (var index = 0; index < values.Count; index++)
        {
            array.SetValue(values[index], index);
        }

        return array;
    }

    private IEnumerableCallSite CreateEnumerableCallSiteCore(
        ServiceIdentifier serviceIdentifier,
        Type elementType,
        GeneratedEnumerableFactory materialize,
        CallSiteChain callSiteChain)
    {

        var sequence = serviceIdentifier.ServiceType;
        var descriptors = new List<ServiceDescriptor>();
        for (var index = 0; index < _descriptors.Length; index++)
        {
            var descriptor = _descriptors[index];
            if (descriptor.ServiceType != elementType)
            {
                continue;
            }

            if (!serviceIdentifier.IsKeyed)
            {
                if (!descriptor.IsKeyedService)
                {
                    descriptors.Add(descriptor);
                }
            }
            else if (descriptor.IsKeyedService &&
                (Equals(serviceIdentifier.ServiceKey, KeyedService.AnyKey) ||
                 Equals(descriptor.ServiceKey, serviceIdentifier.ServiceKey) ||
                 Equals(descriptor.ServiceKey, KeyedService.AnyKey)))
            {
                descriptors.Add(descriptor);
            }
        }

        var callSites = new ServiceCallSite[descriptors.Count];
        for (var index = 0; index < descriptors.Count; index++)
        {
            var descriptor = descriptors[index];
            var descriptorIdentifier = descriptor.IsKeyedService
                ? ServiceIdentifier.FromKeyedServiceType(elementType, descriptor.ServiceKey)
                : ServiceIdentifier.FromServiceType(elementType);
            var elementIdentifier = Equals(serviceIdentifier.ServiceKey, KeyedService.AnyKey)
                ? descriptorIdentifier
                : ServiceIdentifier.FromKeyedServiceType(elementType, serviceIdentifier.ServiceKey!);
            callSites[index] = CreateCallSite(
                descriptor,
                serviceIdentifier.IsKeyed ? elementIdentifier : descriptorIdentifier,
                callSiteChain,
                _descriptorLookup[descriptorIdentifier].GetSlot(descriptor));
        }

        return new IEnumerableCallSite(sequence, callSites, new ResultCache(ServiceLifetime.Transient, new ServiceCacheKey(serviceIdentifier, 0)), materialize);
    }

    private ServiceCallSite CreateCallSite(
        ServiceDescriptor descriptor,
        ServiceIdentifier identifier,
        CallSiteChain chain,
        int slot = 0,
        bool allowUnresolved = false,
        IReadOnlyList<Type?>? suppliedTypes = null,
        string? selectedIdentity = null)
    {
        _ = allowUnresolved;
        var cache = new ResultCache(descriptor.Lifetime, new ServiceCacheKey(identifier, slot));
        var instance = descriptor.IsKeyedService ? descriptor.KeyedImplementationInstance : descriptor.ImplementationInstance;
        if (instance is object)
        {
            return new ConstantCallSite(descriptor.ServiceType, instance);
        }

        if (descriptor.IsKeyedService && descriptor.KeyedImplementationFactory is Func<IServiceProvider, object?, object> keyedFactory)
        {
            return new FactoryCallSite(descriptor.ServiceType, provider => keyedFactory(provider, identifier.ServiceKey), cache);
        }

        if (descriptor.ImplementationFactory is Func<IServiceProvider, object> factory)
        {
            return new FactoryCallSite(descriptor.ServiceType, factory, cache);
        }

        var implementationType = descriptor.IsKeyedService
            ? descriptor.KeyedImplementationType
            : descriptor.ImplementationType;
        if (implementationType is not Type implementation ||
            !TryGetGeneratedActivation(descriptor, implementation, out var generatedActivation))
        {
            throw MissingActivation(implementationType ?? descriptor.ServiceType);
        }

        // As upstream's CreateConstructorCallSite: the service and the type it activates join the resolution path while
        // its constructor's parameters resolve, and leave it once they have, so a later sibling resolving the same
        // service (another constructor, or a sequence) is not taken for a cycle.
        chain.Add(identifier, implementation);
        try
        {
            var candidates = new List<GeneratedActivationDescriptor>(1 + generatedActivation.Alternatives.Count)
            {
                generatedActivation,
            };
            for (var index = 0; index < generatedActivation.Alternatives.Count; index++)
            {
                candidates.Add(generatedActivation.Alternatives[index]);
            }

            if (suppliedTypes is null && selectedIdentity is null)
            {
                return CreateContainerConstructorCallSite(descriptor, identifier, implementation, candidates, cache, chain);
            }

            string? shapeError = null;
            var sawShapeMatch = suppliedTypes is null;
            ConstructorCallSite? selectedCallSite = null;
            var selectedParameterCount = -1;
            foreach (var activation in candidates)
            {
                if (selectedIdentity is not null && activation.Identity != selectedIdentity)
                {
                    continue;
                }

                int[]? suppliedIndexes = null;
                if (suppliedTypes is not null)
                {
                    if (!TryMapSuppliedParameters(activation.Parameters, suppliedTypes, out var mappedIndexes, out var mapError))
                    {
                        shapeError ??= mapError;
                        if (activation.IsPreferred)
                        {
                            break;
                        }

                        continue;
                    }

                    suppliedIndexes = mappedIndexes;
                    sawShapeMatch = true;
                }

                var parameterCallSites = new ServiceCallSite?[activation.Parameters.Count];
                var valid = true;
                for (var index = 0; index < activation.Parameters.Count; index++)
                {
                    if (suppliedTypes is not null && suppliedIndexes![index] >= 0)
                    {
                        continue;
                    }

                    var parameter = activation.Parameters[index];
                    var parameterKey = parameter.LookupMode == ServiceKeyLookupMode.InheritKey
                        ? identifier.ServiceKey
                        : parameter.ServiceKey;
                    var parameterIdentifier = parameterKey is null
                        ? ServiceIdentifier.FromServiceType(parameter.ParameterType)
                        : ServiceIdentifier.FromKeyedServiceType(parameter.ParameterType, parameterKey);
                    var parameterCallSite = GetCallSite(parameterIdentifier, chain);
                    if (parameterCallSite is null && !parameter.HasDefaultValue)
                    {
                        valid = false;
                        break;
                    }

                    parameterCallSites[index] = parameterCallSite;
                }

                if (valid)
                {
                    var indexes = suppliedTypes is null
                        ? CreateUnsuppliedIndexes(activation.Parameters.Count)
                        : suppliedIndexes!;
                    var candidateCallSite = new ConstructorCallSite(
                        descriptor.ServiceType,
                        activation.ImplementationType,
                        activation,
                        parameterCallSites,
                        indexes,
                        cache);
                    if (selectedCallSite is not null)
                    {
                        if (selectedParameterCount == activation.Parameters.Count)
                        {
                            throw new InvalidOperationException(SR.Format(SR.AmbiguousConstructorMatch, implementation));
                        }

                        break;
                    }

                    selectedCallSite = candidateCallSite;
                    selectedParameterCount = activation.Parameters.Count;
                    if (activation.IsPreferred)
                    {
                        break;
                    }
                }
                else if (activation.IsPreferred)
                {
                    break;
                }
            }

            if (selectedCallSite is not null)
            {
                return selectedCallSite;
            }

            if (shapeError is not null && suppliedTypes is not null && !sawShapeMatch)
            {
                throw new ArgumentException(shapeError, nameof(suppliedTypes));
            }

            throw new InvalidOperationException(SR.Format(SR.CtorNotLocated, implementation));
        }
        finally
        {
            chain.Remove(identifier);
        }
    }

    // Upstream's CreateConstructorCallSite: the container takes the longest constructor whose parameters it can all
    // resolve (parameters with defaults need no service); a shorter resolvable one is ambiguous unless its parameter
    // types are all among that constructor's. A type with one constructor reports the parameter it cannot resolve.
    // Upstream activates any concrete type through reflection; the port activates the types whose activation metadata the
    // generator emitted. An abstract type or interface gets upstream's message; a concrete one says what is missing.
    internal static InvalidOperationException MissingActivation(Type implementationType) =>
        implementationType.IsAbstract || implementationType.IsInterface
            ? new InvalidOperationException(SR.Format(SR.CtorNotLocated, implementationType))
            : new InvalidOperationException(
                $"No generated activation metadata exists for '{implementationType}'. The NetWasm dependency injection " +
                "generator emits it for each type a registration or an ActivatorUtilities call in the program names " +
                "statically; name the type in one.");

    private ConstructorCallSite CreateContainerConstructorCallSite(
        ServiceDescriptor descriptor,
        ServiceIdentifier identifier,
        Type implementationType,
        List<GeneratedActivationDescriptor> candidates,
        ResultCache cache,
        CallSiteChain chain)
    {
        if (candidates.Count == 0)
        {
            throw new InvalidOperationException(SR.Format(SR.NoConstructorMatch, implementationType));
        }

        if (candidates.Count == 1)
        {
            var only = candidates[0];
            return new ConstructorCallSite(
                descriptor.ServiceType,
                only.ImplementationType,
                only,
                CreateArgumentCallSites(identifier, implementationType, only, chain, throwIfCallSiteNotFound: true)!,
                CreateUnsuppliedIndexes(only.Parameters.Count),
                cache);
        }

        var ordered = new List<GeneratedActivationDescriptor>(candidates.Count);
        foreach (var candidate in candidates)
        {
            // A stable insertion by descending parameter count, as upstream sorts its constructors.
            var position = ordered.Count;
            while (position > 0 && ordered[position - 1].Parameters.Count < candidate.Parameters.Count)
            {
                position--;
            }

            ordered.Insert(position, candidate);
        }

        GeneratedActivationDescriptor? best = null;
        ServiceCallSite?[]? bestCallSites = null;
        HashSet<Type>? bestParameterTypes = null;
        foreach (var activation in ordered)
        {
            var callSites = CreateArgumentCallSites(identifier, implementationType, activation, chain, throwIfCallSiteNotFound: false);
            if (callSites is null)
            {
                continue;
            }

            if (best is null)
            {
                best = activation;
                bestCallSites = callSites;
                continue;
            }

            if (bestParameterTypes is null)
            {
                bestParameterTypes = new HashSet<Type>();
                foreach (var parameter in best.Parameters)
                {
                    bestParameterTypes.Add(parameter.ParameterType);
                }
            }

            foreach (var parameter in activation.Parameters)
            {
                if (!bestParameterTypes.Contains(parameter.ParameterType))
                {
                    throw new InvalidOperationException(string.Join(
                        Environment.NewLine,
                        SR.Format(SR.AmbiguousConstructorException, implementationType),
                        FormatConstructor(best),
                        FormatConstructor(activation)));
                }
            }
        }

        if (best is null)
        {
            throw new InvalidOperationException(SR.Format(SR.UnableToActivateTypeException, implementationType));
        }

        return new ConstructorCallSite(
            descriptor.ServiceType,
            best.ImplementationType,
            best,
            bestCallSites!,
            CreateUnsuppliedIndexes(best.Parameters.Count),
            cache);
    }

    // Upstream's CreateArgumentCallSites: a call site per parameter; a parameter with no service and no default
    // value either fails the constructor (null) or, for a type's only constructor, throws naming it.
    private ServiceCallSite?[]? CreateArgumentCallSites(
        ServiceIdentifier identifier,
        Type implementationType,
        GeneratedActivationDescriptor activation,
        CallSiteChain chain,
        bool throwIfCallSiteNotFound)
    {
        var callSites = new ServiceCallSite?[activation.Parameters.Count];
        for (var index = 0; index < activation.Parameters.Count; index++)
        {
            var parameter = activation.Parameters[index];
            var parameterKey = parameter.LookupMode == ServiceKeyLookupMode.InheritKey
                ? identifier.ServiceKey
                : parameter.ServiceKey;
            var parameterIdentifier = parameterKey is null
                ? ServiceIdentifier.FromServiceType(parameter.ParameterType)
                : ServiceIdentifier.FromKeyedServiceType(parameter.ParameterType, parameterKey);
            var callSite = GetCallSite(parameterIdentifier, chain);
            if (callSite is null && !parameter.HasDefaultValue)
            {
                if (throwIfCallSiteNotFound)
                {
                    throw new InvalidOperationException(SR.Format(SR.CannotResolveService, parameter.ParameterType, implementationType));
                }

                return null;
            }

            callSites[index] = callSite;
        }

        return callSites;
    }

    // The form a constructor's reflection ToString takes, as upstream's ambiguity message prints the constructors.
    private static string FormatConstructor(GeneratedActivationDescriptor activation)
    {
        var builder = new System.Text.StringBuilder("Void .ctor(");
        for (var index = 0; index < activation.Parameters.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(", ");
            }

            builder.Append(FormatTypeName(activation.Parameters[index].ParameterType));
        }

        return builder.Append(')').ToString();
    }

    // Type.FormatTypeName: a primitive or nested type (or an array of one) by its name, any other by ToString.
    private static string FormatTypeName(Type type)
    {
        var root = type;
        while (root.HasElementType)
        {
            root = root.GetElementType()!;
        }

        return root.IsPrimitive || root.IsNested || root == typeof(void) ? type.Name : type.ToString();
    }

    private static int[] CreateUnsuppliedIndexes(int count)
    {
        var indexes = new int[count];
        Array.Fill(indexes, -1);
        return indexes;
    }

    private bool TryGetGeneratedActivation(
        ServiceDescriptor descriptor,
        Type implementationType,
        out GeneratedActivationDescriptor activation)
    {
        if (descriptor is GeneratedServiceDescriptor generated)
        {
            activation = generated.Activation;
            return true;
        }

        return _generatedActivations.TryGetValue(
            (descriptor.ServiceType, implementationType, descriptor.ServiceKey),
            out activation!);
    }

    private bool TryMapSuppliedParameters(
        IReadOnlyList<GeneratedParameter> parameters,
        IReadOnlyList<Type?> suppliedTypes,
        out int[] suppliedIndexes,
        out string? error)
    {
        suppliedIndexes = CreateUnsuppliedIndexes(parameters.Count);
        error = null;
        if (suppliedTypes.Count > parameters.Count)
        {
            error = "Generated activation received more supplied arguments than any constructor metadata allows.";
            return false;
        }

        for (var suppliedIndex = 0; suppliedIndex < suppliedTypes.Count; suppliedIndex++)
        {
            var suppliedType = suppliedTypes[suppliedIndex];
            var match = -1;
            var matches = 0;
            for (var parameterIndex = 0; parameterIndex < parameters.Count; parameterIndex++)
            {
                if (suppliedIndexes[parameterIndex] >= 0)
                {
                    continue;
                }

                if (suppliedType is null || IsSuppliedTypeCompatible(suppliedType, parameters[parameterIndex].ParameterType))
                {
                    match = parameterIndex;
                    matches++;
                }
            }

            if (matches == 0)
            {
                error = suppliedType is null
                    ? "A null supplied argument has no remaining constructor parameter position."
                    : $"No generated constructor parameter has supplied type '{suppliedType}'.";
                return false;
            }

            if (matches > 1)
            {
                error = suppliedType is null
                    ? "A null supplied argument is ambiguous across constructor parameter positions."
                    : $"Supplied type '{suppliedType}' is ambiguous across constructor parameter positions.";
                return false;
            }

            suppliedIndexes[match] = suppliedIndex;
        }

        return true;
    }

    private bool IsSuppliedTypeCompatible(Type suppliedType, Type expectedType)
    {
        if (suppliedType == expectedType)
        {
            return true;
        }

        return _assignabilityLookup.TryGetValue(suppliedType, out var expectedTypes) && expectedTypes.Contains(expectedType);
    }

    private sealed class ServiceDescriptorCacheItem
    {
        private readonly Dictionary<ServiceDescriptor, int> _slotLookup = new();
        private readonly List<ServiceDescriptor> _descriptors = new();

        internal ServiceDescriptor? Last { get; private set; }

        internal ServiceDescriptorCacheItem Add(ServiceDescriptor descriptor)
        {
            Last = descriptor;
            _slotLookup.TryAdd(descriptor, _descriptors.Count);
            _descriptors.Add(descriptor);
            return this;
        }

        // As upstream, the last registration takes slot 0, so a single service and the same registration inside a
        // sequence share one cached instance; earlier registrations take the slots above it.
        internal int GetSlot(ServiceDescriptor descriptor) =>
            _slotLookup.TryGetValue(descriptor, out var index) ? _descriptors.Count - (index + 1) : 0;
    }
}
