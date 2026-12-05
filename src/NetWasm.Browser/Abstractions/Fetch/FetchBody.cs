// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NetWasm.Browser;

/// <summary>The body of a response; it can be read once. Tests create one with <see cref="FromBytes"/> or
/// <see cref="FromText"/>.</summary>
public abstract class FetchBody : IDisposable
{
    private bool used;

    /// <summary>Whether the body has been read.</summary>
    public bool IsRead => used;

    /// <summary>A body holding <paramref name="bytes"/>.</summary>
    public static FetchBody FromBytes(byte[] bytes)
    {
        Guard.NotNull(bytes, nameof(bytes));
        return new BytesBody(bytes);
    }

    /// <summary>A body holding <paramref name="text"/> as UTF-8.</summary>
    public static FetchBody FromText(string text)
    {
        Guard.NotNull(text, nameof(text));
        return new BytesBody(Encoding.UTF8.GetBytes(text));
    }

    /// <summary>Reads the body as text (UTF-8, as fetch does).</summary>
    public Task<string> ReadAsStringAsync(CancellationToken cancellationToken = default)
    {
        MarkRead();
        return ReadStringCoreAsync(cancellationToken);
    }

    /// <summary>Reads the whole body.</summary>
    public Task<byte[]> ReadAsByteArrayAsync(CancellationToken cancellationToken = default)
    {
        MarkRead();
        return ReadBytesCoreAsync(cancellationToken);
    }

    /// <summary>Opens the body as a read-only stream; read it with <c>ReadAsync</c>.</summary>
    public Task<Stream> ReadAsStreamAsync(CancellationToken cancellationToken = default)
    {
        MarkRead();
        return OpenStreamCoreAsync(cancellationToken);
    }

    /// <summary>Releases the body.</summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Reads the body as text.</summary>
    protected abstract Task<string> ReadStringCoreAsync(CancellationToken cancellationToken);

    /// <summary>Reads the whole body.</summary>
    protected abstract Task<byte[]> ReadBytesCoreAsync(CancellationToken cancellationToken);

    /// <summary>Opens the body as a stream.</summary>
    protected abstract Task<Stream> OpenStreamCoreAsync(CancellationToken cancellationToken);

    /// <summary>Releases what the body holds.</summary>
    protected virtual void Dispose(bool disposing)
    {
    }

    /// <summary>Marks the body read for a reader outside this class (browser JSON parses it in JavaScript).</summary>
    internal void Claim() => MarkRead();

    private void MarkRead()
    {
        if (used)
        {
            throw new InvalidOperationException("The response body has already been read.");
        }

        used = true;
    }

    private sealed class BytesBody : FetchBody
    {
        private readonly byte[] bytes;

        public BytesBody(byte[] bytes)
        {
            this.bytes = bytes;
        }

        protected override Task<string> ReadStringCoreAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Encoding.UTF8.GetString(bytes));

        protected override Task<byte[]> ReadBytesCoreAsync(CancellationToken cancellationToken) => Task.FromResult(bytes);

        protected override Task<Stream> OpenStreamCoreAsync(CancellationToken cancellationToken) =>
            Task.FromResult<Stream>(new MemoryStream(bytes, writable: false));
    }
}
