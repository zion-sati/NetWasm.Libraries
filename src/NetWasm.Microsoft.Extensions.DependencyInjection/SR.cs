// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Upstream's Resources/Strings.resx entries this port raises, verbatim (Microsoft.Extensions.DependencyInjection
// and, for the extensions it implements on the provider, Microsoft.Extensions.DependencyInjection.Abstractions).

using System;
using System.Globalization;

namespace Microsoft.Extensions.DependencyInjection.ServiceLookup;

internal static class SR
{
    internal const string AmbiguousConstructorMatch = "Multiple constructors accepting all given argument types have been found in type '{0}'. There should only be one applicable constructor.";
    internal const string CtorNotLocated = "A suitable constructor for type '{0}' could not be located. Ensure the type is concrete and all parameters of a public constructor are either registered as services or passed as arguments. Also ensure no extraneous arguments are provided.";
    internal const string AmbiguousConstructorException = "Unable to activate type '{0}'. The following constructors are ambiguous:";
    internal const string AotCannotCreateEnumerableValueType = "Unable to create an Enumerable service of type '{0}' because it is a ValueType. Native code to support creating Enumerable services might not be available with native AOT.";
    internal const string CannotResolveService = "Unable to resolve service for type '{0}' while attempting to activate '{1}'.";
    internal const string CircularDependencyException = "A circular dependency was detected for the service of type '{0}'.";
    internal const string DirectScopedResolvedFromRootException = "Cannot resolve {1} service '{0}' from root provider.";
    internal const string KeyedServiceAnyKeyUsedToResolveService = "KeyedService.AnyKey cannot be used to resolve a single service.";
    internal const string NoConstructorMatch = "A suitable constructor for type '{0}' could not be located. Ensure the type is concrete and services are registered for all parameters of a public constructor.";
    internal const string NoKeyedServiceRegistered = "No keyed service for type '{0}' using key type '{1}' has been registered.";
    internal const string NoServiceRegistered = "No service for type '{0}' has been registered.";
    internal const string ScopedInSingletonException = "Cannot consume {2} service '{0}' from {3} '{1}'.";
    internal const string ScopedResolvedFromRootException = "Cannot resolve '{0}' from root provider because it requires {2} service '{1}'.";
    internal const string UnableToActivateTypeException = "No constructor for type '{0}' can be instantiated using services from the service container and default values.";

    internal static string Format(string format, params object?[] args) => string.Format(CultureInfo.CurrentCulture, format, args);
}
