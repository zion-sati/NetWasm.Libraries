// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.Browser.Interop;

namespace NetWasm.Browser;

/// <summary>The browser's <c>fetch</c>.</summary>
internal sealed class BrowserFetchClient : IFetchClient
{
    public async Task<FetchResponse> SendAsync(FetchRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var pairs = new string[request.Headers.Count * 2];
        var i = 0;
        foreach (var header in request.Headers)
        {
            pairs[i++] = header.Key;
            pairs[i++] = header.Value;
        }

        var content = request.Content;
        var kind = content is null ? 0 : content.IsText ? 1 : 2;
        int result;
        using (var abort = BrowserAbortSignal.From(cancellationToken))
        {
            result = await FetchInterop.Send(request.Method, request.Url, pairs, kind,
                kind == 1 ? content!.ToText() : null, kind == 2 ? content!.ToByteArray() : null, content?.ContentType,
                (int)request.Credentials, (int)request.Mode, (int)request.Cache, (int)request.Redirect,
                request.ReferrerPolicy, request.KeepAlive, abort.Id).ConfigureAwait(false);
        }

        var id = Check.Int32(result, cancellationToken);
        var headers = new FetchHeaders();
        var flat = FetchInterop.Headers(id);
        for (var h = 0; h + 1 < flat.Length; h += 2)
        {
            headers.Add(flat[h], flat[h + 1]);
        }

        return new FetchResponse((HttpStatusCode)FetchInterop.Status(id), new BrowserFetchBody(id), headers,
            FetchInterop.FinalUrl(id), FetchInterop.Redirected(id) != 0, FetchInterop.StatusText(id));
    }

    /// <summary>Results of fetch calls: a network failure surfaces as <see cref="FetchException"/>.</summary>
    internal static class Check
    {
        public static void ThrowIfError(int result, CancellationToken cancellationToken)
        {
            if (BrowserResult.IsError(result))
            {
                var exception = BrowserResult.ToException(result, cancellationToken);
                throw exception is BrowserException { Error: BrowserError.Network } network
                    ? new FetchException(network.Message)
                    : exception;
            }
        }

        public static int Int32(int result, CancellationToken cancellationToken)
        {
            ThrowIfError(result, cancellationToken);
            return BrowserResult.TakeInt32(result, CancellationToken.None);
        }

        public static string String(int result, CancellationToken cancellationToken)
        {
            ThrowIfError(result, cancellationToken);
            return BrowserResult.TakeString(result, CancellationToken.None);
        }

        public static byte[] Bytes(int result, CancellationToken cancellationToken)
        {
            ThrowIfError(result, cancellationToken);
            return BrowserResult.TakeBytes(result, CancellationToken.None);
        }
    }
}
