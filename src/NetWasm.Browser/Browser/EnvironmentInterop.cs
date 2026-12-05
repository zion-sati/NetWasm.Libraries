// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices.JavaScript;

namespace NetWasm.Browser;

/// <summary>Imports from <c>NetWasm.Browser.environment</c> (<c>build/js/environment.mjs</c>).</summary>
internal static partial class EnvironmentInterop
{
    private const string Module = "NetWasm.Browser.environment";

    internal const int Online = 1;
    internal const int Visibility = 2;
    internal const int ColorScheme = 3;
    internal const int ReducedMotion = 4;
    internal const int PixelRatio = 5;
    internal const int Languages = 6;

    [JSImport("online", Module)] internal static partial int IsOnline();
    [JSImport("visible", Module)] internal static partial int IsVisible();
    [JSImport("colorScheme", Module)] internal static partial int GetColorScheme();
    [JSImport("reducedMotion", Module)] internal static partial int PrefersReducedMotion();
    [JSImport("pixelRatio", Module)] internal static partial double DevicePixelRatio();
    [JSImport("languages", Module)] internal static partial string[] GetLanguages();
    [JSImport("subscribe", Module)] internal static partial JSSubscription Subscribe(int kind, Action<int> callback);
    [JSImport("mediaQuery", Module)] internal static partial int MediaQuery(string query);
    [JSImport("mediaMatches", Module)] internal static partial int MediaMatches(int id);
    [JSImport("watchMediaQuery", Module)] internal static partial JSSubscription WatchMediaQuery(int id, Action<int> callback);
}
