// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;

namespace NetWasm.Browser;

/// <summary>An HTTP request for <see cref="IFetchClient"/>. Fetch's options default to the browser's defaults.</summary>
public sealed class FetchRequest
{
    /// <summary>A request with the given method, such as <c>"PUT"</c>, and URL (absolute, or relative to the page or
    /// worker).</summary>
    public FetchRequest(string method, string url)
    {
        Guard.NotNull(method, nameof(method));
        Guard.NotNull(url, nameof(url));
        if (method.Length == 0)
        {
            throw new ArgumentException("A method cannot be empty.", nameof(method));
        }

        Method = method;
        Url = url;
    }

    /// <summary>The HTTP method.</summary>
    public string Method { get; }

    /// <summary>The URL.</summary>
    public string Url { get; }

    /// <summary>The request headers.</summary>
    public FetchHeaders Headers { get; } = new();

    /// <summary>The body; <see langword="null"/> for none. Its <c>Content-Type</c> is sent unless
    /// <see cref="Headers"/> sets one.</summary>
    public FetchContent? Content { get; set; }

    /// <summary>Whether credentials are sent.</summary>
    public FetchCredentials Credentials { get; set; }

    /// <summary>The request mode.</summary>
    public FetchMode Mode { get; set; }

    /// <summary>How the HTTP cache is used.</summary>
    public FetchCache Cache { get; set; }

    /// <summary>How redirects are treated.</summary>
    public FetchRedirect Redirect { get; set; }

    /// <summary>The referrer policy, such as <c>"no-referrer"</c>; <see langword="null"/> for the default.</summary>
    public string? ReferrerPolicy { get; set; }

    /// <summary>Whether the request may outlive the page, as fetch's <c>keepalive</c>.</summary>
    public bool KeepAlive { get; set; }

    /// <summary>A GET request.</summary>
    public static FetchRequest Get(string url) => new("GET", url);

    /// <summary>A POST request with a body.</summary>
    public static FetchRequest Post(string url, FetchContent? content) => new("POST", url) { Content = content };

    /// <summary>A PUT request with a body.</summary>
    public static FetchRequest Put(string url, FetchContent? content) => new("PUT", url) { Content = content };

    /// <summary>A PATCH request with a body.</summary>
    public static FetchRequest Patch(string url, FetchContent? content) => new("PATCH", url) { Content = content };

    /// <summary>A DELETE request.</summary>
    public static FetchRequest Delete(string url) => new("DELETE", url);

    /// <summary>A HEAD request.</summary>
    public static FetchRequest Head(string url) => new("HEAD", url);
}
