// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Threading;
using System.Threading.Tasks;

namespace NetWasm.Browser;

/// <summary>Sends HTTP requests with the browser's <c>fetch</c>. The browser implementation is
/// <c>Fetch.Default</c>; tests pass a fake.</summary>
public interface IFetchClient
{
    /// <summary>Sends a request. Any status code is a response; only a network failure throws
    /// (<see cref="FetchException"/>), and cancelling throws <see cref="System.OperationCanceledException"/>.</summary>
    Task<FetchResponse> SendAsync(FetchRequest request, CancellationToken cancellationToken = default);
}
