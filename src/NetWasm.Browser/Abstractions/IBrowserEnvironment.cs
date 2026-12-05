// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;

namespace NetWasm.Browser;

/// <summary>Facts and signals about the environment the app runs in.</summary>
/// <remarks>
/// Each event attaches its JavaScript listener when its first handler is added and detaches it when the last is
/// removed, so an unused signal costs nothing. Where a realm lacks a signal (a worker has no document), the property
/// reports the default noted on it and the event is never raised.
/// </remarks>
public interface IBrowserEnvironment
{
    /// <summary>The kind of environment: a page, a worker or Node.js.</summary>
    JavaScriptRealm Realm { get; }

    /// <summary>Whether the browser reports a network connection (<c>navigator.onLine</c>); <see langword="true"/>
    /// where it cannot tell.</summary>
    bool IsOnline { get; }

    /// <summary>Raised when <see cref="IsOnline"/> changes.</summary>
    event EventHandler? OnlineChanged;

    /// <summary>Whether the page is visible (<c>document.visibilityState</c>); <see langword="true"/> outside a page.</summary>
    bool IsVisible { get; }

    /// <summary>Raised when <see cref="IsVisible"/> changes.</summary>
    event EventHandler? VisibilityChanged;

    /// <summary>The colour scheme the user prefers; <see cref="ColorScheme.Light"/> outside a page.</summary>
    ColorScheme ColorScheme { get; }

    /// <summary>Raised when <see cref="ColorScheme"/> changes.</summary>
    event EventHandler? ColorSchemeChanged;

    /// <summary>Whether the user asks for reduced motion (<c>prefers-reduced-motion</c>); <see langword="false"/>
    /// outside a page.</summary>
    bool PrefersReducedMotion { get; }

    /// <summary>Raised when <see cref="PrefersReducedMotion"/> changes.</summary>
    event EventHandler? PrefersReducedMotionChanged;

    /// <summary>Device pixels per CSS pixel (<c>devicePixelRatio</c>); 1 outside a page.</summary>
    double DevicePixelRatio { get; }

    /// <summary>Raised when <see cref="DevicePixelRatio"/> changes, for example when the page is zoomed or moved to
    /// another screen.</summary>
    event EventHandler? DevicePixelRatioChanged;

    /// <summary>The user's preferred languages, most preferred first (<c>navigator.languages</c>).</summary>
    IReadOnlyList<string> Languages { get; }

    /// <summary>Raised when <see cref="Languages"/> changes.</summary>
    event EventHandler? LanguagesChanged;

    /// <summary>Watches a media query, such as <c>(min-width: 900px)</c>. Dispose the result to stop.</summary>
    /// <exception cref="PlatformNotSupportedException">Outside a page, where there is no <c>matchMedia</c>.</exception>
    IMediaQuery WatchMediaQuery(string query);
}
