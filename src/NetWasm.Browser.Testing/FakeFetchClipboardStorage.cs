// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NetWasm.Browser.Testing;

/// <summary>An <see cref="IFetchClient"/> that answers from routes or a handler and records every request. A request
/// nothing answers gets a 404.</summary>
public sealed class FakeFetchClient : IFetchClient
{
    private readonly List<(string Method, string Url, Func<FetchRequest, FetchResponse> Respond)> routes = new();
    private readonly List<FetchRequest> requests = new();

    /// <summary>Answers requests that no route matches; the default answers 404.</summary>
    public Func<FetchRequest, FetchResponse> Fallback { get; set; } = _ => new FetchResponse(HttpStatusCode.NotFound, FetchBody.FromText(""));

    /// <summary>Every request sent, in order.</summary>
    public IReadOnlyList<FetchRequest> Requests => requests;

    /// <summary>A text response.</summary>
    public static FetchResponse Text(string text, HttpStatusCode statusCode = HttpStatusCode.OK, string contentType = "text/plain; charset=utf-8")
    {
        var headers = new FetchHeaders();
        headers.Set("content-type", contentType);
        return new FetchResponse(statusCode, FetchBody.FromText(text), headers);
    }

    /// <summary>A JSON response from serialized JSON.</summary>
    public static FetchResponse Json(string json, HttpStatusCode statusCode = HttpStatusCode.OK) => Text(json, statusCode, "application/json");

    /// <summary>A binary response.</summary>
    public static FetchResponse Bytes(byte[] bytes, HttpStatusCode statusCode = HttpStatusCode.OK)
    {
        var headers = new FetchHeaders();
        headers.Set("content-type", "application/octet-stream");
        return new FetchResponse(statusCode, FetchBody.FromBytes(bytes), headers);
    }

    /// <summary>Answers requests with this method (case-sensitive, as HTTP methods are) and URL.</summary>
    public FakeFetchClient Map(string method, string url, Func<FetchRequest, FetchResponse> respond)
    {
        if (method is null) throw new ArgumentNullException(nameof(method));
        if (url is null) throw new ArgumentNullException(nameof(url));
        if (respond is null) throw new ArgumentNullException(nameof(respond));
        routes.Add((method, url, respond));
        return this;
    }

    /// <inheritdoc/>
    public Task<FetchResponse> SendAsync(FetchRequest request, CancellationToken cancellationToken = default)
    {
        FakeTurn.Advance();
        if (request is null) throw new ArgumentNullException(nameof(request));
        cancellationToken.ThrowIfCancellationRequested();
        requests.Add(request);
        for (var i = routes.Count - 1; i >= 0; i--)
        {
            var route = routes[i];
            if (route.Method == request.Method && route.Url == request.Url)
            {
                return Task.FromResult(route.Respond(request));
            }
        }

        return Task.FromResult(Fallback(request));
    }
}

/// <summary>An <see cref="IClipboard"/> in memory. As in a browser, each write replaces everything on it.</summary>
public sealed class FakeClipboard : IClipboard
{
    /// <inheritdoc/>
    public bool IsSupported { get; set; } = true;

    /// <summary>When set, every call throws <see cref="UnauthorizedAccessException"/>, as a browser does without a
    /// user gesture.</summary>
    public bool DenyAccess { get; set; }

    /// <summary>The plain text on the clipboard.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>The HTML on the clipboard, if any.</summary>
    public string? Html { get; set; }

    /// <summary>The PNG image on the clipboard, if any.</summary>
    public byte[]? Image { get; set; }

    /// <inheritdoc/>
    public Task SetTextAsync(string text, CancellationToken cancellationToken = default)
    {
        if (text is null) throw new ArgumentNullException(nameof(text));
        FakeTurn.Advance();
        Check(cancellationToken);
        Text = text;
        Html = null;
        Image = null;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<string> GetTextAsync(CancellationToken cancellationToken = default)
    {
        FakeTurn.Advance();
        Check(cancellationToken);
        return Task.FromResult(Text);
    }

    /// <inheritdoc/>
    public Task SetHtmlAsync(string html, string? plainText = null, CancellationToken cancellationToken = default)
    {
        if (html is null) throw new ArgumentNullException(nameof(html));
        FakeTurn.Advance();
        Check(cancellationToken);
        Html = html;
        Text = plainText ?? html;
        Image = null;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<string?> GetHtmlAsync(CancellationToken cancellationToken = default)
    {
        FakeTurn.Advance();
        Check(cancellationToken);
        return Task.FromResult(Html);
    }

    /// <inheritdoc/>
    public Task<byte[]?> GetImageAsync(CancellationToken cancellationToken = default)
    {
        FakeTurn.Advance();
        Check(cancellationToken);
        // A copy, as the browser gives: changing it does not change the clipboard.
        return Task.FromResult((byte[]?)Image?.Clone());
    }

    /// <inheritdoc/>
    public Task SetImageAsync(byte[] png, CancellationToken cancellationToken = default)
    {
        if (png is null) throw new ArgumentNullException(nameof(png));
        FakeTurn.Advance();
        Check(cancellationToken);
        Image = (byte[])png.Clone();
        Text = string.Empty;
        Html = null;
        return Task.CompletedTask;
    }

    private void Check(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsSupported) throw new PlatformNotSupportedException("The fake clipboard is set as unsupported.");
        if (DenyAccess) throw new UnauthorizedAccessException("The fake clipboard denies access.");
    }
}

/// <summary>An <see cref="IKeyValueStorage"/> in memory, keeping insertion order.</summary>
public sealed class FakeKeyValueStorage : IKeyValueStorage
{
    private readonly List<KeyValuePair<string, string>> items = new();

    /// <inheritdoc/>
    public bool IsAvailable { get; set; } = true;

    /// <summary>When set, a <see cref="SetItem"/> that would make keys and values exceed this many UTF-16 characters
    /// throws <see cref="BrowserException"/> with <see cref="BrowserError.QuotaExceeded"/>.</summary>
    public int? QuotaCharacters { get; set; }

    /// <inheritdoc/>
    public int Count => Require().Count;

    /// <inheritdoc/>
    public IReadOnlyList<string> Keys
    {
        get
        {
            var keys = new List<string>();
            foreach (var item in Require()) keys.Add(item.Key);
            return keys;
        }
    }

    /// <inheritdoc/>
    public string? GetItem(string key)
    {
        var index = IndexOf(key);
        return index < 0 ? null : items[index].Value;
    }

    /// <inheritdoc/>
    public void SetItem(string key, string value)
    {
        if (value is null) throw new ArgumentNullException(nameof(value));
        var index = IndexOf(key);
        if (QuotaCharacters is int quota)
        {
            var size = 0;
            for (var i = 0; i < items.Count; i++)
            {
                if (i != index) size += items[i].Key.Length + items[i].Value.Length;
            }

            if (size + key.Length + value.Length > quota)
            {
                throw new BrowserException(BrowserError.QuotaExceeded, "The fake storage is full.");
            }
        }

        var entry = new KeyValuePair<string, string>(key, value);
        if (index < 0) items.Add(entry); else items[index] = entry;
    }

    /// <inheritdoc/>
    public bool RemoveItem(string key)
    {
        var index = IndexOf(key);
        if (index < 0) return false;
        items.RemoveAt(index);
        return true;
    }

    /// <inheritdoc/>
    public bool ContainsKey(string key) => IndexOf(key) >= 0;

    /// <inheritdoc/>
    public void Clear() => Require().Clear();

    private List<KeyValuePair<string, string>> Require()
    {
        if (!IsAvailable) throw new PlatformNotSupportedException("The fake storage is set as unavailable.");
        return items;
    }

    private int IndexOf(string key)
    {
        if (key is null) throw new ArgumentNullException(nameof(key));
        var list = Require();
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].Key == key) return i;
        }

        return -1;
    }
}

/// <summary>An <see cref="IStorageManager"/> with settable answers.</summary>
public sealed class FakeStorageManager : IStorageManager
{
    /// <inheritdoc/>
    public bool IsSupported { get; set; } = true;

    /// <summary>The usage <see cref="EstimateAsync"/> reports.</summary>
    public long Usage { get; set; }

    /// <summary>The quota <see cref="EstimateAsync"/> reports.</summary>
    public long Quota { get; set; } = 1L << 30;

    /// <summary>Whether storage is persistent.</summary>
    public bool IsPersisted { get; set; }

    /// <summary>Whether <see cref="PersistAsync"/> is granted.</summary>
    public bool GrantPersistence { get; set; } = true;

    /// <inheritdoc/>
    public Task<StorageEstimate> EstimateAsync(CancellationToken cancellationToken = default)
    {
        FakeTurn.Advance();
        Check(cancellationToken);
        return Task.FromResult(new StorageEstimate(Usage, Quota));
    }

    /// <inheritdoc/>
    public Task<bool> PersistAsync(CancellationToken cancellationToken = default)
    {
        FakeTurn.Advance();
        Check(cancellationToken);
        if (GrantPersistence) IsPersisted = true;
        return Task.FromResult(IsPersisted);
    }

    /// <inheritdoc/>
    public Task<bool> IsPersistedAsync(CancellationToken cancellationToken = default)
    {
        FakeTurn.Advance();
        Check(cancellationToken);
        return Task.FromResult(IsPersisted);
    }

    private void Check(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsSupported) throw new PlatformNotSupportedException("The fake storage manager is set as unsupported.");
    }
}
