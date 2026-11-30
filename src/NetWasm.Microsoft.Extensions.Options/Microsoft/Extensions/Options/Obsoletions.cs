// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.Extensions.Options
{
    // The obsoletion this assembly declares, as dotnet/runtime's shared Obsoletions list names it.
    internal static class Obsoletions
    {
        internal const string SharedUrlFormat = "https://aka.ms/dotnet-warnings/{0}";

        internal const string IStartupValidatorMessage = "Implement IAsyncStartupValidator instead.";
        internal const string IStartupValidatorDiagId = "SYSLIB0066";
    }
}
