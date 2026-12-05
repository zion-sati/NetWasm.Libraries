// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Net;

namespace NetWasm.Browser;

/// <summary>A request that failed: a network error (no <see cref="StatusCode"/>), or a status code that
/// <see cref="FetchResponse.EnsureSuccessStatusCode"/> rejected.</summary>
public sealed class FetchException : BrowserException
{
    /// <summary>A network failure.</summary>
    public FetchException()
        : base(BrowserError.Network, "The request failed.")
    {
    }

    /// <summary>A network failure with a message.</summary>
    public FetchException(string message)
        : base(BrowserError.Network, message)
    {
    }

    /// <summary>A network failure with a message and an inner exception.</summary>
    public FetchException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>A response whose status code was rejected.</summary>
    public FetchException(HttpStatusCode statusCode, string message)
        : base(BrowserError.None, message)
    {
        StatusCode = statusCode;
    }

    /// <summary>The rejected status code; <see langword="null"/> for a network failure.</summary>
    public HttpStatusCode? StatusCode { get; }
}
