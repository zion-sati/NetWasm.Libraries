// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Microsoft.Extensions.DependencyInjection.ServiceLookup;

internal sealed partial class ServiceProviderEngineScope : IServiceScope, IServiceProvider, IServiceScopeFactory, IKeyedServiceProvider, IGeneratedActivator, IDisposable, IAsyncDisposable
{
    internal ServiceProviderEngineScope(ServiceProvider provider, bool isRootScope)
    {
        ResolvedServices = _resolvedServices;
        Provider = provider;
        IsRoot = isRootScope;
        Root = isRootScope ? this : provider.Root;
    }

    internal ServiceProvider Provider { get; }

    internal ServiceProviderEngineScope Root { get; }

    internal bool IsRoot { get; }

    public IServiceProvider ServiceProvider => this;

    public object? GetService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        ThrowIfDisposed();
        return Provider.GetService(ServiceIdentifier.FromServiceType(serviceType), this);
    }

    public IServiceScope CreateScope()
    {
        ThrowIfDisposed();
        return new ServiceProviderEngineScope(Provider, false);
    }

    public object? GetKeyedService(Type serviceType, object? serviceKey)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        global::Microsoft.Extensions.DependencyInjection.ServiceProvider.ValidateServiceKey(serviceType, serviceKey);
        ThrowIfDisposed();
        return Provider.GetService(ServiceIdentifier.FromKeyedServiceType(serviceType, serviceKey!), this);
    }

    public object GetRequiredKeyedService(Type serviceType, object? serviceKey)
    {
        var service = GetKeyedService(serviceType, serviceKey);
        return service ?? throw global::Microsoft.Extensions.DependencyInjection.ServiceProvider.NoRegisteredService(serviceType, serviceKey);
    }

    object? IGeneratedActivator.Create(Type instanceType, object?[] parameters, Type?[] parameterTypes, string? selectedIdentity) =>
        Provider.CreateGenerated(this, instanceType, parameters, parameterTypes, selectedIdentity);

    internal bool TryGetResolved(ServiceCacheKey key, out object? value) => _resolvedServices.TryGetValue(key, out value);

    internal void SetResolved(ServiceCacheKey key, object? value) => _resolvedServices[key] = value;

    internal void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, typeof(ServiceProvider));
    }
}
