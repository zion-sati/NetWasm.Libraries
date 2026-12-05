// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

namespace NetWasm.Browser;

/// <summary>Whether a request sends credentials (cookies, HTTP authentication), as fetch's <c>credentials</c>.</summary>
public enum FetchCredentials
{
    /// <summary>Only to the same origin (<c>same-origin</c>), the browser's default.</summary>
    SameOrigin = 0,

    /// <summary>Never (<c>omit</c>).</summary>
    Omit = 1,

    /// <summary>Always, also cross-origin (<c>include</c>).</summary>
    Include = 2,
}

/// <summary>The request mode, as fetch's <c>mode</c>.</summary>
public enum FetchMode
{
    /// <summary>Cross-origin requests follow CORS (<c>cors</c>), the default.</summary>
    Cors = 0,

    /// <summary>Same-origin requests only (<c>same-origin</c>).</summary>
    SameOrigin = 1,

    /// <summary>Cross-origin without CORS; the response is opaque (<c>no-cors</c>).</summary>
    NoCors = 2,
}

/// <summary>How a request uses the HTTP cache, as fetch's <c>cache</c>.</summary>
public enum FetchCache
{
    /// <summary>The browser's normal rules (<c>default</c>).</summary>
    Default = 0,

    /// <summary>Neither read nor write the cache (<c>no-store</c>).</summary>
    NoStore = 1,

    /// <summary>Skip the cache, then store the response (<c>reload</c>).</summary>
    Reload = 2,

    /// <summary>Revalidate a cached response before using it (<c>no-cache</c>).</summary>
    NoCache = 3,

    /// <summary>Use any cached response, stale or not (<c>force-cache</c>).</summary>
    ForceCache = 4,

    /// <summary>Use only a cached response (<c>only-if-cached</c>, same-origin only).</summary>
    OnlyIfCached = 5,
}

/// <summary>How a request treats redirects, as fetch's <c>redirect</c>.</summary>
public enum FetchRedirect
{
    /// <summary>Follow them (<c>follow</c>), the default.</summary>
    Follow = 0,

    /// <summary>Fail the request (<c>error</c>).</summary>
    Error = 1,

    /// <summary>Return the redirect response (<c>manual</c>); in a browser it is opaque.</summary>
    Manual = 2,
}
