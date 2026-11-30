// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;

namespace Microsoft.Extensions.DependencyInjection.ServiceLookup;

// Upstream's CallSiteValidator over this port's call sites: each call site tree's first scoped service, found once and
// cached by the call site's cache key; a singleton that consumes a scoped service fails when its tree is validated, and a
// service whose tree holds a scoped service fails when the root provider resolves it.
internal sealed class CallSiteValidator
{
    // Keys are services being resolved via GetService, values - first scoped service in their call site tree.
    // NetWasm: a Dictionary, as NetWasm runs one thread; upstream's is concurrent.
    private readonly Dictionary<ServiceCacheKey, Type?> _scopedServices = new();

    internal void ValidateCallSite(ServiceCallSite callSite) => VisitCallSite(callSite, default);

    internal void ValidateResolution(ServiceCallSite callSite, ServiceProviderEngineScope scope)
    {
        if (scope.IsRoot
            && _scopedServices.TryGetValue(callSite.Cache.Key, out Type? scopedService)
            && scopedService != null)
        {
            Type serviceType = callSite.ServiceType;
            if (serviceType == scopedService)
            {
                throw new InvalidOperationException(
                    SR.Format(SR.DirectScopedResolvedFromRootException, callSite.ServiceType,
                        nameof(ServiceLifetime.Scoped).ToLowerInvariant()));
            }

            throw new InvalidOperationException(
                SR.Format(SR.ScopedResolvedFromRootException,
                    callSite.ServiceType,
                    scopedService,
                    nameof(ServiceLifetime.Scoped).ToLowerInvariant()));
        }
    }

    private Type? VisitCallSite(ServiceCallSite callSite, CallSiteValidatorState argument)
    {
        // First, check if we have encountered this call site before to prevent visiting call site trees that have already been visited
        // If firstScopedServiceInCallSiteTree is null there are no scoped dependencies in this service's call site tree
        // If firstScopedServiceInCallSiteTree has a value, it contains the first scoped service in this service's call site tree
        if (!_scopedServices.TryGetValue(callSite.Cache.Key, out Type? firstScopedServiceInCallSiteTree))
        {
            // This call site wasn't cached yet, walk the tree
            firstScopedServiceInCallSiteTree = VisitCacheLocation(callSite, argument);

            // Cache the result
            _scopedServices[callSite.Cache.Key] = firstScopedServiceInCallSiteTree;
        }

        // If there is a scoped service in the call site tree, make sure we are not resolving it from a singleton
        if (firstScopedServiceInCallSiteTree != null && argument.Singleton != null)
        {
            throw new InvalidOperationException(SR.Format(SR.ScopedInSingletonException,
                callSite.ServiceType,
                argument.Singleton.ServiceType,
                nameof(ServiceLifetime.Scoped).ToLowerInvariant(),
                nameof(ServiceLifetime.Singleton).ToLowerInvariant()
                ));
        }

        return firstScopedServiceInCallSiteTree;
    }

    // Upstream's CallSiteVisitor.VisitCallSite: dispatch on where the call site caches its result.
    private Type? VisitCacheLocation(ServiceCallSite callSite, CallSiteValidatorState argument) => callSite.Cache.Location switch
    {
        CallSiteResultCacheLocation.Root => VisitRootCache(callSite, argument),
        CallSiteResultCacheLocation.Scope => VisitScopeCache(callSite, argument),
        CallSiteResultCacheLocation.Dispose => VisitCallSiteMain(callSite, argument),
        CallSiteResultCacheLocation.None => VisitCallSiteMain(callSite, argument),
        _ => throw new ArgumentOutOfRangeException(nameof(callSite)),
    };

    private Type? VisitCallSiteMain(ServiceCallSite callSite, CallSiteValidatorState state) => callSite switch
    {
        ConstructorCallSite constructor => VisitConstructor(constructor, state),
        IEnumerableCallSite enumerable => VisitIEnumerable(enumerable, state),
        _ => null,
    };

    private Type? VisitConstructor(ConstructorCallSite constructorCallSite, CallSiteValidatorState state)
    {
        Type? result = null;
        foreach (ServiceCallSite? parameterCallSite in constructorCallSite.ParameterCallSites)
        {
            // A parameter supplied by the caller or filled from its default value has no call site.
            if (parameterCallSite is null)
            {
                continue;
            }

            Type? scoped = VisitCallSite(parameterCallSite, state);
            result ??= scoped;
        }
        return result;
    }

    private Type? VisitIEnumerable(IEnumerableCallSite enumerableCallSite, CallSiteValidatorState state)
    {
        Type? result = null;
        foreach (ServiceCallSite serviceCallSite in enumerableCallSite.ServiceCallSites)
        {
            Type? scoped = VisitCallSite(serviceCallSite, state);
            result ??= scoped;
        }
        return result;
    }

    private Type? VisitRootCache(ServiceCallSite singletonCallSite, CallSiteValidatorState state)
    {
        state.Singleton = singletonCallSite;
        return VisitCallSiteMain(singletonCallSite, state);
    }

    private Type? VisitScopeCache(ServiceCallSite scopedCallSite, CallSiteValidatorState state)
    {
        // We are fine with having ServiceScopeService requested by singletons
        if (scopedCallSite.ServiceType == typeof(IServiceScopeFactory))
        {
            return null;
        }

        VisitCallSiteMain(scopedCallSite, state);
        return scopedCallSite.ServiceType;
    }

    private struct CallSiteValidatorState
    {
        public ServiceCallSite? Singleton { get; set; }
    }
}
