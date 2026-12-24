// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection.Generated;
using Microsoft.Extensions.DependencyInjection.ServiceLookup;

// The container's mutable state and the members that guard it, for one thread: NetWasm runs one. ThreadSafe/ContainerState.cs
// is the same members for a program with threads; a build compiles one of the two.
namespace Microsoft.Extensions.DependencyInjection
{
    public sealed partial class ServiceProvider
    {
        private readonly Dictionary<ServiceIdentifier, ServiceAccessor> _serviceAccessors = new();
    }
}

namespace Microsoft.Extensions.DependencyInjection.Generated
{
    public static partial class GeneratedActivationRegistry
    {
        private static readonly List<GeneratedActivationManifest> Manifests = new();
        private static readonly HashSet<GeneratedActivationManifest> Registered = new();

        /// <summary>Registers one generated assembly catalog.</summary>
        public static void Register(GeneratedActivationManifest manifest)
        {
            ArgumentNullException.ThrowIfNull(manifest);
            if (Registered.Add(manifest))
            {
                Manifests.Add(manifest);
                PublishActivatorUtilitiesMetadata(manifest);
            }
        }
    }
}

namespace Microsoft.Extensions.DependencyInjection.ServiceLookup
{
    internal sealed partial class CallSiteFactory
    {
        private readonly Dictionary<ServiceCacheKey, ServiceCallSite> _callSiteCache = new();
    }

    internal sealed partial class CallSiteValidator
    {
        // Keys are services being resolved via GetService, values - first scoped service in their call site tree.
        private readonly Dictionary<ServiceCacheKey, Type?> _scopedServices = new();
    }

    internal sealed partial class CallSiteRuntimeResolver
    {
        internal object? Resolve(ServiceCallSite callSite, ServiceProviderEngineScope scope)
        {
            var targetScope = callSite.Cache.Location == CallSiteResultCacheLocation.Root ? scope.Root : scope;
            if (callSite.Cache.Location is CallSiteResultCacheLocation.Root or CallSiteResultCacheLocation.Scope &&
                targetScope.TryGetResolved(callSite.Cache.Key, out var cached))
            {
                return cached;
            }

            // As upstream: a singleton is created in the root scope, which then owns all that is created for it.
            var value = Visit(callSite, targetScope);
            if (callSite.Cache.Location is CallSiteResultCacheLocation.Root or CallSiteResultCacheLocation.Scope)
            {
                targetScope.SetResolved(callSite.Cache.Key, value);
            }

            if (value is not null && callSite.Cache.Location is not CallSiteResultCacheLocation.None)
            {
                targetScope.CaptureDisposable(value);
            }

            return value;
        }
    }

    internal sealed partial class ServiceProviderEngineScope
    {
        private readonly Dictionary<ServiceCacheKey, object?> _resolvedServices = new();
        private readonly List<object> _disposables = new();
        private bool _disposed;

        internal Dictionary<ServiceCacheKey, object?> ResolvedServices { get; }

        internal void CaptureDisposable(object value)
        {
            if (value is IDisposable || value is IAsyncDisposable)
            {
                _disposables.Add(value);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            for (var index = _disposables.Count - 1; index >= 0; index--)
            {
                if (_disposables[index] is IDisposable disposable)
                {
                    disposable.Dispose();
                }
                else
                {
                    throw new InvalidOperationException("An asynchronous disposable was resolved from a synchronous scope.");
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            for (var index = _disposables.Count - 1; index >= 0; index--)
            {
                if (_disposables[index] is IAsyncDisposable asyncDisposable)
                {
                    await asyncDisposable.DisposeAsync();
                }
                else if (_disposables[index] is IDisposable disposable)
                {
                    disposable.Dispose();
                }
            }
        }
    }
}
