// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace NetWasm.Browser;

/// <summary>An HTTP response. Dispose it to release its body.</summary>
public sealed class FetchResponse : IDisposable
{
    private readonly FetchBody body;
    private bool disposed;

    /// <summary>A response, for example for a test fake.</summary>
    public FetchResponse(HttpStatusCode statusCode, FetchBody? body = null, FetchHeaders? headers = null,
        string? url = null, bool redirected = false, string? statusText = null)
    {
        StatusCode = statusCode;
        this.body = body ?? FetchBody.FromBytes(Array.Empty<byte>());
        Headers = headers ?? new FetchHeaders();
        Url = url ?? string.Empty;
        Redirected = redirected;
        StatusText = statusText ?? string.Empty;
    }

    /// <summary>The HTTP status code; 0 for an opaque response.</summary>
    public HttpStatusCode StatusCode { get; }

    /// <summary>The status text, such as <c>"Not Found"</c>; often empty over HTTP/2.</summary>
    public string StatusText { get; }

    /// <summary>Whether the status code is 200-299.</summary>
    public bool IsSuccessStatusCode => (int)StatusCode is >= 200 and <= 299;

    /// <summary>The final URL, after any redirects.</summary>
    public string Url { get; }

    /// <summary>Whether a redirect was followed.</summary>
    public bool Redirected { get; }

    /// <summary>The response headers.</summary>
    public FetchHeaders Headers { get; }

    /// <summary>Throws <see cref="FetchException"/> unless <see cref="IsSuccessStatusCode"/>.</summary>
    public FetchResponse EnsureSuccessStatusCode()
    {
        if (!IsSuccessStatusCode)
        {
            throw new FetchException(StatusCode, "Response status code does not indicate success: " +
                ((int)StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture) +
                (StatusText.Length > 0 ? " (" + StatusText + ")." : "."));
        }

        return this;
    }

    /// <summary>Reads the body as text (UTF-8, as fetch does). The body can be read once.</summary>
    public Task<string> ReadAsStringAsync(CancellationToken cancellationToken = default) =>
        Body.ReadAsStringAsync(cancellationToken);

    /// <summary>Reads the whole body. The body can be read once.</summary>
    public Task<byte[]> ReadAsByteArrayAsync(CancellationToken cancellationToken = default) =>
        Body.ReadAsByteArrayAsync(cancellationToken);

    /// <summary>Opens the body as a read-only stream; read it with <c>ReadAsync</c>. The body can be read once.</summary>
    public Task<Stream> ReadAsStreamAsync(CancellationToken cancellationToken = default) =>
        Body.ReadAsStreamAsync(cancellationToken);

    /// <summary>Reads the body as JSON with System.Text.Json source-generated metadata.</summary>
    public async Task<T?> ReadFromJsonAsync<T>(JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken = default)
    {
        Guard.NotNull(typeInfo, nameof(typeInfo));
        var bytes = await ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize(bytes, typeInfo);
    }

    /// <summary>Reads the body as JSON with a generated <see cref="BrowserJsonContext"/>'s metadata. A browser response
    /// is parsed by the browser where it is, so its text never crosses to C#.</summary>
    public async Task<T?> ReadFromJsonAsync<T>(BrowserJsonTypeInfo<T> typeInfo, CancellationToken cancellationToken = default) =>
        await BrowserJson.ReadResponseAsync(this, typeInfo, cancellationToken).ConfigureAwait(false);

    /// <summary>Releases the body.</summary>
    public void Dispose()
    {
        if (!disposed)
        {
            disposed = true;
            body.Dispose();
        }
    }

    internal FetchBody BodyForInterop => Body;

    private FetchBody Body
    {
        get
        {
            Guard.NotDisposed(disposed, this);
            return body;
        }
    }
}
