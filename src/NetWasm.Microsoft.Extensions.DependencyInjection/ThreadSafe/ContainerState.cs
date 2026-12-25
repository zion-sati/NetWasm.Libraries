// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection.Generated;
using Microsoft.Extensions.DependencyInjection.ServiceLookup;

// The container's mutable state and the members that guard it, for a program with threads, with upstream's locking.
// SingleThread/ContainerState.cs is the same members for one thread; a build compiles one of the two.
namespace Microsoft.Extensions.DependencyInjection
{
    public sealed partial class ServiceProvider
    {
        private readonly ConcurrentDictionary<ServiceIdentifier, ServiceAccessor> _serviceAccessors = new();
    }
}

namespace Microsoft.Extensions.DependencyInjection.Generated
{
    public static partial class GeneratedActivationRegistry
    {
        // Module initializers of different assemblies can run at once, and beside a container that reads the catalogs.
        private static readonly AppendOnlyList<GeneratedActivationManifest> Manifests = new();
        private static readonly HashSet<GeneratedActivationManifest> Registered = new();
        private static readonly object RegistrationGate = new();

        /// <summary>Registers one generated assembly catalog.</summary>
        public static void Register(GeneratedActivationManifest manifest)
        {
            ArgumentNullException.ThrowIfNull(manifest);
            lock (RegistrationGate)
            {
                if (Registered.Add(manifest))
                {
                    Manifests.Add(manifest);
                    PublishActivatorUtilitiesMetadata(manifest);
                }
            }
        }
    }
}

namespace Microsoft.Extensions.DependencyInjection.ServiceLookup
{
    internal sealed partial class CallSiteFactory
    {
        // Two threads can build one service's call site at once. Building runs no application code, and a service is
        // shared by its cache key, not by its call site, so either call site serves.
        private readonly ConcurrentDictionary<ServiceCacheKey, ServiceCallSite> _callSiteCache = new();
    }

    internal sealed partial class CallSiteValidator
    {
        // Keys are services being resolved via GetService, values - first scoped service in their call site tree.
        private readonly ConcurrentDictionary<ServiceCacheKey, Type?> _scopedServices = new();
    }

    internal sealed partial class CallSiteRuntimeResolver
    {
        internal object? Resolve(ServiceCallSite callSite, ServiceProviderEngineScope scope) => callSite.Cache.Location switch
        {
            CallSiteResultCacheLocation.Root => ResolveOnce(callSite, scope.Root, scope.Root.GetSingletonGate),
            CallSiteResultCacheLocation.Scope when scope.IsRoot => ResolveOnce(callSite, scope, scope.GetSingletonGate),
            CallSiteResultCacheLocation.Scope => ResolveOnce(callSite, scope, scope.GetScopeGate),
            CallSiteResultCacheLocation.Dispose => scope.CaptureDisposable(Visit(callSite, scope)),
            _ => Visit(callSite, scope),
        };

        // As upstream: a singleton is created under its own lock, in the root scope, and a scoped service under its
        // scope's lock.
        private object? ResolveOnce(
            ServiceCallSite callSite,
            ServiceProviderEngineScope owner,
            Func<ServiceCacheKey, object> getGate)
        {
            if (owner.TryGetResolved(callSite.Cache.Key, out var resolved))
            {
                return resolved;
            }

            lock (getGate(callSite.Cache.Key))
            {
                if (owner.TryGetResolved(callSite.Cache.Key, out resolved))
                {
                    return resolved;
                }

                resolved = owner.CaptureDisposable(Visit(callSite, owner));
                owner.SetResolved(callSite.Cache.Key, resolved);
                return resolved;
            }
        }
    }

    internal sealed partial class ServiceProviderEngineScope
    {
        private readonly ConcurrentDictionary<ServiceCacheKey, object?> _resolvedServices = new();
        private readonly ConcurrentDictionary<ServiceCacheKey, object> _singletonGates = new();
        private readonly List<object> _disposables = new();
        private bool _disposed;

        internal ConcurrentDictionary<ServiceCacheKey, object?> ResolvedServices { get; }

        internal object GetSingletonGate(ServiceCacheKey key) => _singletonGates.GetOrAdd(key, static _ => new object());

        // The scope's own lock, which also guards its disposables.
        internal object GetScopeGate(ServiceCacheKey key) => _resolvedServices;

        internal object? CaptureDisposable(object? value)
        {
            if (ReferenceEquals(this, value) || value is not (IDisposable or IAsyncDisposable))
            {
                return value;
            }

            lock (_resolvedServices)
            {
                if (!_disposed)
                {
                    _disposables.Add(value);
                    return value;
                }
            }

            // Created while another thread disposed the scope. Application code runs outside the lock.
            if (value is IDisposable disposable)
            {
                disposable.Dispose();
            }
            else
            {
                Task.Run(() => ((IAsyncDisposable)value).DisposeAsync().AsTask()).GetAwaiter().GetResult();
            }

            throw new ObjectDisposedException(nameof(IServiceProvider));
        }

        public void Dispose()
        {
            if (!BeginDispose())
            {
                return;
            }

            for (var index = _disposables.Count - 1; index >= 0; index--)
            {
                if (_disposables[index] is IDisposable disposable)
                {
                    disposable.Dispose();
                }
                else
                {
                    throw new InvalidOperationException(
                        $"'{_disposables[index].GetType()}' type only implements IAsyncDisposable. Use DisposeAsync to dispose the container.");
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (!BeginDispose())
            {
                return;
            }

            for (var index = _disposables.Count - 1; index >= 0; index--)
            {
                if (_disposables[index] is IAsyncDisposable asyncDisposable)
                {
                    await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                }
                else
                {
                    ((IDisposable)_disposables[index]).Dispose();
                }
            }
        }

        // One caller disposes. After this no service is captured, so the list is read without the lock.
        private bool BeginDispose()
        {
            lock (_resolvedServices)
            {
                if (_disposed)
                {
                    return false;
                }

                _disposed = true;
                return true;
            }
        }
    }
}
