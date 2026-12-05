// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using NetWasm.Browser.Interop;

namespace NetWasm.Browser;

/// <summary>Facts and signals about the environment the app runs in.</summary>
/// <remarks>
/// Use <see cref="Default"/> where code should be testable (pass it as an <see cref="IBrowserEnvironment"/>), and the
/// static members where it need not be.
/// </remarks>
public static class BrowserEnvironment
{
    /// <summary>The environment the app runs in.</summary>
    public static IBrowserEnvironment Default { get; } = new Current();

    /// <inheritdoc cref="IBrowserEnvironment.Realm"/>
    public static JavaScriptRealm Realm => Default.Realm;

    /// <inheritdoc cref="IBrowserEnvironment.IsOnline"/>
    public static bool IsOnline => Default.IsOnline;

    /// <inheritdoc cref="IBrowserEnvironment.IsVisible"/>
    public static bool IsVisible => Default.IsVisible;

    /// <inheritdoc cref="IBrowserEnvironment.ColorScheme"/>
    public static ColorScheme ColorScheme => Default.ColorScheme;

    /// <inheritdoc cref="IBrowserEnvironment.PrefersReducedMotion"/>
    public static bool PrefersReducedMotion => Default.PrefersReducedMotion;

    /// <inheritdoc cref="IBrowserEnvironment.DevicePixelRatio"/>
    public static double DevicePixelRatio => Default.DevicePixelRatio;

    /// <inheritdoc cref="IBrowserEnvironment.Languages"/>
    public static IReadOnlyList<string> Languages => Default.Languages;

    /// <inheritdoc cref="IBrowserEnvironment.OnlineChanged"/>
    public static event EventHandler? OnlineChanged { add => Default.OnlineChanged += value; remove => Default.OnlineChanged -= value; }

    /// <inheritdoc cref="IBrowserEnvironment.VisibilityChanged"/>
    public static event EventHandler? VisibilityChanged { add => Default.VisibilityChanged += value; remove => Default.VisibilityChanged -= value; }

    /// <inheritdoc cref="IBrowserEnvironment.ColorSchemeChanged"/>
    public static event EventHandler? ColorSchemeChanged { add => Default.ColorSchemeChanged += value; remove => Default.ColorSchemeChanged -= value; }

    /// <inheritdoc cref="IBrowserEnvironment.PrefersReducedMotionChanged"/>
    public static event EventHandler? PrefersReducedMotionChanged { add => Default.PrefersReducedMotionChanged += value; remove => Default.PrefersReducedMotionChanged -= value; }

    /// <inheritdoc cref="IBrowserEnvironment.DevicePixelRatioChanged"/>
    public static event EventHandler? DevicePixelRatioChanged { add => Default.DevicePixelRatioChanged += value; remove => Default.DevicePixelRatioChanged -= value; }

    /// <inheritdoc cref="IBrowserEnvironment.LanguagesChanged"/>
    public static event EventHandler? LanguagesChanged { add => Default.LanguagesChanged += value; remove => Default.LanguagesChanged -= value; }

    /// <inheritdoc cref="IBrowserEnvironment.WatchMediaQuery"/>
    public static IMediaQuery WatchMediaQuery(string query) => Default.WatchMediaQuery(query);

    private sealed class Current : IBrowserEnvironment
    {
        private readonly SharedSubscription online;
        private readonly SharedSubscription visibility;
        private readonly SharedSubscription colorScheme;
        private readonly SharedSubscription reducedMotion;
        private readonly SharedSubscription pixelRatio;
        private readonly SharedSubscription languages;

        public Current()
        {
            online = Signal(EnvironmentInterop.Online);
            visibility = Signal(EnvironmentInterop.Visibility);
            colorScheme = Signal(EnvironmentInterop.ColorScheme);
            reducedMotion = Signal(EnvironmentInterop.ReducedMotion);
            pixelRatio = Signal(EnvironmentInterop.PixelRatio);
            languages = Signal(EnvironmentInterop.Languages);
        }

        public JavaScriptRealm Realm => (JavaScriptRealm)CoreInterop.Realm();

        public bool IsOnline => EnvironmentInterop.IsOnline() != 0;

        public bool IsVisible => EnvironmentInterop.IsVisible() != 0;

        public ColorScheme ColorScheme => (ColorScheme)EnvironmentInterop.GetColorScheme();

        public bool PrefersReducedMotion => EnvironmentInterop.PrefersReducedMotion() != 0;

        public double DevicePixelRatio => EnvironmentInterop.DevicePixelRatio();

        public IReadOnlyList<string> Languages => EnvironmentInterop.GetLanguages();

        public event EventHandler? OnlineChanged { add => online.Add(value); remove => online.Remove(value); }

        public event EventHandler? VisibilityChanged { add => visibility.Add(value); remove => visibility.Remove(value); }

        public event EventHandler? ColorSchemeChanged { add => colorScheme.Add(value); remove => colorScheme.Remove(value); }

        public event EventHandler? PrefersReducedMotionChanged { add => reducedMotion.Add(value); remove => reducedMotion.Remove(value); }

        public event EventHandler? DevicePixelRatioChanged { add => pixelRatio.Add(value); remove => pixelRatio.Remove(value); }

        public event EventHandler? LanguagesChanged { add => languages.Add(value); remove => languages.Remove(value); }

        public IMediaQuery WatchMediaQuery(string query)
        {
            ArgumentNullException.ThrowIfNull(query);
            var id = EnvironmentInterop.MediaQuery(query);
            if (id == 0)
            {
                throw new PlatformNotSupportedException("Media queries need a page: there is no matchMedia here.");
            }

            return new MediaQuery(query, new BrowserHandle(id));
        }

        private SharedSubscription Signal(int kind) => new(this, callback => EnvironmentInterop.Subscribe(kind, callback));
    }

    private sealed class MediaQuery : IMediaQuery
    {
        private readonly BrowserHandle handle;
        private readonly SharedSubscription changes;

        public MediaQuery(string query, BrowserHandle handle)
        {
            Query = query;
            this.handle = handle;
            changes = new SharedSubscription(this, callback => EnvironmentInterop.WatchMediaQuery(handle.Id, callback));
        }

        public string Query { get; }

        public bool Matches
        {
            get
            {
                handle.ThrowIfDisposed();
                return EnvironmentInterop.MediaMatches(handle.Id) != 0;
            }
        }

        public event EventHandler? Changed
        {
            add { handle.ThrowIfDisposed(); changes.Add(value); }
            remove => changes.Remove(value);
        }

        public void Dispose()
        {
            changes.Detach();
            handle.Dispose();
        }
    }
}
