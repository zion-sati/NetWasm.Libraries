// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Threading;

namespace NetWasm.Browser;

/// <summary>Turns a browser error into the .NET exception callers expect.</summary>
internal static class BrowserErrors
{
    public static Exception Create(BrowserError error, string message, CancellationToken cancellationToken)
    {
        // The caller's token decides cancellation: WebKit reports a custom abort reason as a plain AbortError.
        if (cancellationToken.IsCancellationRequested && (error == BrowserError.Abort || error == BrowserError.Timeout))
        {
            return new OperationCanceledException(message, cancellationToken);
        }

        return error switch
        {
            BrowserError.Abort => new OperationCanceledException(message),
            BrowserError.Timeout => new TimeoutException(message),
            BrowserError.NotAllowed or BrowserError.Security => new UnauthorizedAccessException(message),
            BrowserError.NotSupported => new PlatformNotSupportedException(message),
            _ => new BrowserException(error, message),
        };
    }

    public static string Name(BrowserError error) => error switch
    {
        BrowserError.None => "",
        BrowserError.Abort => "AbortError",
        BrowserError.Timeout => "TimeoutError",
        BrowserError.NotAllowed => "NotAllowedError",
        BrowserError.Security => "SecurityError",
        BrowserError.QuotaExceeded => "QuotaExceededError",
        BrowserError.NotFound => "NotFoundError",
        BrowserError.InvalidState => "InvalidStateError",
        BrowserError.NotSupported => "NotSupportedError",
        BrowserError.Network => "NetworkError",
        BrowserError.Data => "DataError",
        BrowserError.Constraint => "ConstraintError",
        BrowserError.Syntax => "SyntaxError",
        BrowserError.Type => "TypeError",
        BrowserError.Range => "RangeError",
        BrowserError.Encoding => "EncodingError",
        BrowserError.TransactionInactive => "TransactionInactiveError",
        BrowserError.ReadOnly => "ReadOnlyError",
        BrowserError.Version => "VersionError",
        BrowserError.DataClone => "DataCloneError",
        BrowserError.InvalidAccess => "InvalidAccessError",
        _ => "Error",
    };
}
