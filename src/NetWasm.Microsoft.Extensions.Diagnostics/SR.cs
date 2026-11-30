// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Upstream's Resources/Strings.resx entries for Microsoft.Extensions.Diagnostics, verbatim.

using System.Globalization;

namespace System
{
    internal static partial class SR
    {
        internal const string InvalidScope = "The meter factory does not allow a custom scope value when creating a meter.";
        internal const string MoreThanOneWildcard = "Only one wildcard character is allowed in category name.";

        internal static string Format(string resourceFormat, object? p1) => string.Format(CultureInfo.CurrentCulture, resourceFormat, p1);

        internal static string Format(string resourceFormat, object? p1, object? p2) => string.Format(CultureInfo.CurrentCulture, resourceFormat, p1, p2);

        internal static string Format(string resourceFormat, object? p1, object? p2, object? p3) => string.Format(CultureInfo.CurrentCulture, resourceFormat, p1, p2, p3);

        internal static string Format(string resourceFormat, params object?[]? args) => args is null ? resourceFormat : string.Format(CultureInfo.CurrentCulture, resourceFormat, args);
    }
}
