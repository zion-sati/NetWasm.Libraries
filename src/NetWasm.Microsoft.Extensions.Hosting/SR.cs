// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Upstream's Resources/Strings.resx entries for Microsoft.Extensions.Hosting, verbatim.

using System.Globalization;

namespace System
{
    internal static partial class SR
    {
        internal const string ApplicationNameChangeNotSupported = "The application name changed from \"{0}\" to \"{1}\". Changing host configuration is not supported.";
        internal const string BackgroundServiceExceptionStoppedHost = "The HostOptions.BackgroundServiceExceptionBehavior is configured to StopHost. A BackgroundService has thrown an unhandled exception, and the IHost instance is stopping. To avoid this behavior, configure this to Ignore; however the BackgroundService will not be restarted.";
        internal const string BuildCalled = "Build can only be called once.";
        internal const string ContentRootChangeNotSupported = "The content root changed from \"{0}\" to \"{1}\". Changing host configuration is not supported.";
        internal const string CreateBuilderCallBeforeCreateServiceProvider = "CreateBuilder must be called before CreateServiceProvider";
        internal const string EnvironmentNameChangeNotSupoprted = "The environment name changed from \"{0}\" to \"{1}\". Changing host configuration is not supported.";
        internal const string IHostApplicationLifetimeReplacementNotSupported = "Replacing IHostApplicationLifetime is not supported.";
        internal const string NullIServiceProvider = "The IServiceProviderFactory returned a null IServiceProvider";
        internal const string ResolverReturnedNull = "The resolver returned a null IServiceProviderFactory";

        internal static string Format(string resourceFormat, object? p1) => string.Format(CultureInfo.CurrentCulture, resourceFormat, p1);

        internal static string Format(string resourceFormat, object? p1, object? p2) => string.Format(CultureInfo.CurrentCulture, resourceFormat, p1, p2);

        internal static string Format(string resourceFormat, object? p1, object? p2, object? p3) => string.Format(CultureInfo.CurrentCulture, resourceFormat, p1, p2, p3);

        internal static string Format(string resourceFormat, params object?[]? args) => args is null ? resourceFormat : string.Format(CultureInfo.CurrentCulture, resourceFormat, args);
    }
}
