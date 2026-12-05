// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices.JavaScript;
using NetWasm.Browser;

/// <summary>Environment facts in each realm.</summary>
internal static class EnvironmentChecks
{
    public static void Run(Checks c)
    {
        var page = BrowserEnvironment.Realm == JavaScriptRealm.Window;
        c.True(BrowserEnvironment.Realm is JavaScriptRealm.Window or JavaScriptRealm.Worker, "realm");
        c.True(BrowserEnvironment.IsOnline, "online by default");
        c.True(BrowserEnvironment.IsVisible, "visible by default");
        c.True(BrowserEnvironment.ColorScheme == ColorScheme.Light, "light by default");
        c.True(!BrowserEnvironment.PrefersReducedMotion, "no reduced motion by default");
        c.True(BrowserEnvironment.DevicePixelRatio > 0, "pixel ratio positive");
        c.True(page || BrowserEnvironment.DevicePixelRatio == 1, "pixel ratio 1 outside a page");
        c.True(BrowserEnvironment.Languages.Count > 0 && BrowserEnvironment.Languages[0].Length > 0, "languages");
        c.True(ReferenceEquals(BrowserEnvironment.Default, BrowserEnvironment.Default), "one default");

        EventHandler handler = (_, _) => { };
        BrowserEnvironment.OnlineChanged += handler;
        BrowserEnvironment.ColorSchemeChanged += handler;
        BrowserEnvironment.VisibilityChanged += handler;
        BrowserEnvironment.DevicePixelRatioChanged += handler;
        BrowserEnvironment.LanguagesChanged += handler;
        BrowserEnvironment.PrefersReducedMotionChanged += handler;
        BrowserEnvironment.OnlineChanged -= handler;
        BrowserEnvironment.ColorSchemeChanged -= handler;
        BrowserEnvironment.VisibilityChanged -= handler;
        BrowserEnvironment.DevicePixelRatioChanged -= handler;
        BrowserEnvironment.LanguagesChanged -= handler;
        BrowserEnvironment.PrefersReducedMotionChanged -= handler;

        if (page)
        {
            using var wide = BrowserEnvironment.WatchMediaQuery("(min-width: 1px)");
            c.True(wide.Matches && wide.Query == "(min-width: 1px)", "media query matches");
            using var never = BrowserEnvironment.WatchMediaQuery("(min-width: 100000px)");
            c.True(!never.Matches, "media query does not match");
            never.Changed += handler;
            never.Changed -= handler;
            var disposed = BrowserEnvironment.WatchMediaQuery("(min-width: 1px)");
            disposed.Dispose();
            c.Throws<ObjectDisposedException>(() => _ = disposed.Matches, "disposed media query");
        }
        else
        {
            c.Throws<PlatformNotSupportedException>(() => BrowserEnvironment.WatchMediaQuery("(min-width: 1px)"), "no media queries in a worker");
        }
    }
}

/// <summary>Environment events, driven by Playwright (fixtures/Suite/env-events.mjs).</summary>
public static partial class EnvironmentEvents
{
    private static int online, scheme, motion, query;
    private static IMediaQuery? dark;

    private static void OnOnline(object? sender, EventArgs e) => online++;
    private static void OnScheme(object? sender, EventArgs e) => scheme++;
    private static void OnMotion(object? sender, EventArgs e) => motion++;
    private static void OnQuery(object? sender, EventArgs e) => query++;

    [JSExport("envStart")]
    public static void Start()
    {
        BrowserEnvironment.OnlineChanged += OnOnline;
        BrowserEnvironment.ColorSchemeChanged += OnScheme;
        BrowserEnvironment.PrefersReducedMotionChanged += OnMotion;
        dark = BrowserEnvironment.WatchMediaQuery("(prefers-color-scheme: dark)");
        dark.Changed += OnQuery;
    }

    private static int MatchesDark()
    {
        try
        {
            return dark is not null && dark.Matches ? 1 : 0;
        }
        catch (ObjectDisposedException)
        {
            return -1;
        }
    }

    [JSExport("envStop")]
    public static void Stop()
    {
        BrowserEnvironment.OnlineChanged -= OnOnline;
        BrowserEnvironment.ColorSchemeChanged -= OnScheme;
        BrowserEnvironment.PrefersReducedMotionChanged -= OnMotion;
        dark?.Dispose();
    }

    // online events, IsOnline, scheme events, scheme (1 dark), motion events, reduced (1), query events, dark query matches
    [JSExport("envReport")]
    public static int[] Report() =>
    [
        online, BrowserEnvironment.IsOnline ? 1 : 0, scheme, (int)BrowserEnvironment.ColorScheme,
        motion, BrowserEnvironment.PrefersReducedMotion ? 1 : 0, query, MatchesDark(),
    ];
}
