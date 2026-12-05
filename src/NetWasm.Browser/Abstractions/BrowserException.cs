// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;

namespace NetWasm.Browser;

/// <summary>An error reported by a browser API.</summary>
/// <remarks>
/// Errors with a natural .NET counterpart surface as that type instead: an abort as
/// <see cref="OperationCanceledException"/>, a timeout as <see cref="TimeoutException"/>, a refusal as
/// <see cref="UnauthorizedAccessException"/> and an unsupported operation as <see cref="PlatformNotSupportedException"/>.
/// </remarks>
public class BrowserException : Exception
{
    /// <summary>Creates an exception for an unknown error.</summary>
    public BrowserException()
    {
        Error = BrowserError.Unknown;
    }

    /// <summary>Creates an exception for an unknown error with a message.</summary>
    public BrowserException(string message)
        : base(message)
    {
        Error = BrowserError.Unknown;
    }

    /// <summary>Creates an exception for an unknown error with a message and an inner exception.</summary>
    public BrowserException(string message, Exception innerException)
        : base(message, innerException)
    {
        Error = BrowserError.Unknown;
    }

    /// <summary>Creates an exception for a known kind of error.</summary>
    public BrowserException(BrowserError error, string message)
        : base(message)
    {
        Error = error;
    }

    /// <summary>The kind of error.</summary>
    public BrowserError Error { get; }

    /// <summary>The browser's name for the error, such as <c>QuotaExceededError</c>.</summary>
    public string ErrorName => BrowserErrors.Name(Error);
}
