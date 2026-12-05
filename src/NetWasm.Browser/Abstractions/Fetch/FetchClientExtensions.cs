// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace NetWasm.Browser;

/// <summary>Shortcuts for <see cref="IFetchClient"/>, shaped like <c>HttpClient</c>'s; they work with any client,
/// fakes included.</summary>
public static class FetchClientExtensions
{
    /// <summary>Sends a GET request.</summary>
    public static Task<FetchResponse> GetAsync(this IFetchClient client, string url, CancellationToken cancellationToken = default)
    {
        Guard.NotNull(client, nameof(client));
        return client.SendAsync(FetchRequest.Get(url), cancellationToken);
    }

    /// <summary>Sends a GET request and reads the body as text; a status outside 200-299 throws
    /// <see cref="FetchException"/>.</summary>
    public static async Task<string> GetStringAsync(this IFetchClient client, string url, CancellationToken cancellationToken = default)
    {
        using var response = await client.GetAsync(url, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends a GET request and reads the whole body; a status outside 200-299 throws
    /// <see cref="FetchException"/>.</summary>
    public static async Task<byte[]> GetByteArrayAsync(this IFetchClient client, string url, CancellationToken cancellationToken = default)
    {
        using var response = await client.GetAsync(url, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends a GET request and reads the body as JSON (System.Text.Json source-generated metadata); a status
    /// outside 200-299 throws <see cref="FetchException"/>.</summary>
    public static async Task<T?> GetFromJsonAsync<T>(this IFetchClient client, string url, JsonTypeInfo<T> typeInfo,
        CancellationToken cancellationToken = default)
    {
        using var response = await client.GetAsync(url, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.ReadFromJsonAsync(typeInfo, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends a GET request and reads the body as JSON with a generated <see cref="BrowserJsonContext"/>'s
    /// metadata (in a NetWasm app the browser parses it); a status outside 200-299 throws
    /// <see cref="FetchException"/>.</summary>
    public static async Task<T?> GetFromJsonAsync<T>(this IFetchClient client, string url, BrowserJsonTypeInfo<T> typeInfo,
        CancellationToken cancellationToken = default)
    {
        using var response = await client.GetAsync(url, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.ReadFromJsonAsync(typeInfo, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends a POST request.</summary>
    public static Task<FetchResponse> PostAsync(this IFetchClient client, string url, FetchContent? content,
        CancellationToken cancellationToken = default)
    {
        Guard.NotNull(client, nameof(client));
        return client.SendAsync(FetchRequest.Post(url, content), cancellationToken);
    }

    /// <summary>Sends a POST request with a JSON body (System.Text.Json source-generated metadata).</summary>
    public static Task<FetchResponse> PostAsJsonAsync<T>(this IFetchClient client, string url, T value, JsonTypeInfo<T> typeInfo,
        CancellationToken cancellationToken = default) =>
        client.PostAsync(url, FetchContent.Json(value, typeInfo), cancellationToken);

    /// <summary>Sends a POST request with a JSON body written with a generated <see cref="BrowserJsonContext"/>'s
    /// metadata.</summary>
    public static Task<FetchResponse> PostAsJsonAsync<T>(this IFetchClient client, string url, T value, BrowserJsonTypeInfo<T> typeInfo,
        CancellationToken cancellationToken = default) =>
        client.PostAsync(url, FetchContent.Json(value, typeInfo), cancellationToken);

    /// <summary>Sends a PUT request.</summary>
    public static Task<FetchResponse> PutAsync(this IFetchClient client, string url, FetchContent? content,
        CancellationToken cancellationToken = default)
    {
        Guard.NotNull(client, nameof(client));
        return client.SendAsync(FetchRequest.Put(url, content), cancellationToken);
    }

    /// <summary>Sends a DELETE request.</summary>
    public static Task<FetchResponse> DeleteAsync(this IFetchClient client, string url, CancellationToken cancellationToken = default)
    {
        Guard.NotNull(client, nameof(client));
        return client.SendAsync(FetchRequest.Delete(url), cancellationToken);
    }
}
