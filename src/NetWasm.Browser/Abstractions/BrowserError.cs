// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

namespace NetWasm.Browser;

/// <summary>The kind of error a browser API reported, by its <c>DOMException</c> name.</summary>
public enum BrowserError
{
    /// <summary>No error.</summary>
    None = 0,

    /// <summary><c>AbortError</c>: the operation was aborted.</summary>
    Abort = 1,

    /// <summary><c>TimeoutError</c>: the operation timed out.</summary>
    Timeout = 2,

    /// <summary><c>NotAllowedError</c>: refused by the user or the browser, for example without a user gesture.</summary>
    NotAllowed = 3,

    /// <summary><c>SecurityError</c>: not allowed in this context, for example outside a secure context.</summary>
    Security = 4,

    /// <summary><c>QuotaExceededError</c>: storage is full.</summary>
    QuotaExceeded = 5,

    /// <summary><c>NotFoundError</c>: the object was not found.</summary>
    NotFound = 6,

    /// <summary><c>InvalidStateError</c>: the object is in the wrong state for the operation.</summary>
    InvalidState = 7,

    /// <summary><c>NotSupportedError</c>: the operation is not supported.</summary>
    NotSupported = 8,

    /// <summary>A network failure, such as a request that never got a response.</summary>
    Network = 9,

    /// <summary><c>DataError</c>: the data is invalid for the operation.</summary>
    Data = 10,

    /// <summary><c>ConstraintError</c>: a constraint was violated.</summary>
    Constraint = 11,

    /// <summary><c>SyntaxError</c>: a string did not have the expected syntax.</summary>
    Syntax = 12,

    /// <summary><c>TypeError</c>: a value had the wrong type.</summary>
    Type = 13,

    /// <summary><c>RangeError</c>: a value was out of range.</summary>
    Range = 14,

    /// <summary><c>EncodingError</c>: an encoding operation failed.</summary>
    Encoding = 15,

    /// <summary><c>TransactionInactiveError</c>, or a request on an IndexedDB transaction that has already finished:
    /// the transaction's code awaited something other than the transaction's own requests, so the browser committed
    /// it.</summary>
    TransactionInactive = 16,

    /// <summary><c>ReadOnlyError</c>: a write in a read-only transaction.</summary>
    ReadOnly = 17,

    /// <summary><c>VersionError</c>: a database opened at a lower version than it has.</summary>
    Version = 18,

    /// <summary><c>DataCloneError</c>: a value that cannot be stored.</summary>
    DataClone = 19,

    /// <summary><c>InvalidAccessError</c>: an operation the object does not allow.</summary>
    InvalidAccess = 20,

    /// <summary>An error the package has no code for; <see cref="Exception.Message"/> starts with its name.</summary>
    Unknown = 255,
}
