// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;

namespace NetWasm.Browser;

/// <summary>A media query whose result is watched (<c>matchMedia</c>). Dispose it to stop watching.</summary>
public interface IMediaQuery : IDisposable
{
    /// <summary>The query, such as <c>(min-width: 900px)</c>.</summary>
    string Query { get; }

    /// <summary>Whether the query currently matches.</summary>
    bool Matches { get; }

    /// <summary>Raised when <see cref="Matches"/> changes.</summary>
    event EventHandler? Changed;
}
