// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace NetWasm.Browser;

/// <summary>HTTP with the browser's <c>fetch</c>, in pages, workers and Node.js; no <c>HttpClient</c>.</summary>
/// <remarks>
/// Use <see cref="Default"/> where code should be testable (pass it as an <see cref="IFetchClient"/>; the shortcuts in
/// <see cref="FetchClientExtensions"/> work on any client), and the static members where it need not be.
/// </remarks>
public static class Fetch
{
    /// <summary>The browser's fetch.</summary>
    public static IFetchClient Default { get; } = new BrowserFetchClient();

    /// <inheritdoc cref="IFetchClient.SendAsync"/>
    public static Task<FetchResponse> SendAsync(FetchRequest request, CancellationToken cancellationToken = default) =>
        Default.SendAsync(request, cancellationToken);

    /// <inheritdoc cref="FetchClientExtensions.GetAsync"/>
    public static Task<FetchResponse> GetAsync(string url, CancellationToken cancellationToken = default) =>
        Default.GetAsync(url, cancellationToken);

    /// <inheritdoc cref="FetchClientExtensions.GetStringAsync"/>
    public static Task<string> GetStringAsync(string url, CancellationToken cancellationToken = default) =>
        Default.GetStringAsync(url, cancellationToken);

    /// <inheritdoc cref="FetchClientExtensions.GetByteArrayAsync"/>
    public static Task<byte[]> GetByteArrayAsync(string url, CancellationToken cancellationToken = default) =>
        Default.GetByteArrayAsync(url, cancellationToken);

    /// <inheritdoc cref="FetchClientExtensions.GetFromJsonAsync"/>
    public static Task<T?> GetFromJsonAsync<T>(string url, JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken = default) =>
        Default.GetFromJsonAsync(url, typeInfo, cancellationToken);

    /// <inheritdoc cref="FetchClientExtensions.GetFromJsonAsync{T}(IFetchClient, string, BrowserJsonTypeInfo{T}, CancellationToken)"/>
    public static Task<T?> GetFromJsonAsync<T>(string url, BrowserJsonTypeInfo<T> typeInfo, CancellationToken cancellationToken = default) =>
        Default.GetFromJsonAsync(url, typeInfo, cancellationToken);

    /// <inheritdoc cref="FetchClientExtensions.PostAsync"/>
    public static Task<FetchResponse> PostAsync(string url, FetchContent? content, CancellationToken cancellationToken = default) =>
        Default.PostAsync(url, content, cancellationToken);

    /// <inheritdoc cref="FetchClientExtensions.PostAsJsonAsync"/>
    public static Task<FetchResponse> PostAsJsonAsync<T>(string url, T value, JsonTypeInfo<T> typeInfo,
        CancellationToken cancellationToken = default) =>
        Default.PostAsJsonAsync(url, value, typeInfo, cancellationToken);

    /// <inheritdoc cref="FetchClientExtensions.PostAsJsonAsync{T}(IFetchClient, string, T, BrowserJsonTypeInfo{T}, CancellationToken)"/>
    public static Task<FetchResponse> PostAsJsonAsync<T>(string url, T value, BrowserJsonTypeInfo<T> typeInfo,
        CancellationToken cancellationToken = default) =>
        Default.PostAsJsonAsync(url, value, typeInfo, cancellationToken);

    /// <inheritdoc cref="FetchClientExtensions.PutAsync"/>
    public static Task<FetchResponse> PutAsync(string url, FetchContent? content, CancellationToken cancellationToken = default) =>
        Default.PutAsync(url, content, cancellationToken);

    /// <inheritdoc cref="FetchClientExtensions.DeleteAsync"/>
    public static Task<FetchResponse> DeleteAsync(string url, CancellationToken cancellationToken = default) =>
        Default.DeleteAsync(url, cancellationToken);
}
