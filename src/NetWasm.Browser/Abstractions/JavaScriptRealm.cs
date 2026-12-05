// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

namespace NetWasm.Browser;

/// <summary>The kind of JavaScript environment a NetWasm app runs in.</summary>
public enum JavaScriptRealm
{
    /// <summary>The environment could not be identified.</summary>
    Unknown = 0,

    /// <summary>A browser page (a window with a document).</summary>
    Window = 1,

    /// <summary>A Web Worker.</summary>
    Worker = 2,

    /// <summary>Node.js.</summary>
    Node = 3,
}
