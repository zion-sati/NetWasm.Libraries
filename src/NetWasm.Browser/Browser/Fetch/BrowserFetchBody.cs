// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.Browser.Interop;

namespace NetWasm.Browser;

/// <summary>A response body still in the browser, read on demand.</summary>
internal sealed class BrowserFetchBody : FetchBody
{
    private readonly int id;
    private bool closed;

    public BrowserFetchBody(int id)
    {
        this.id = id;
    }

    /// <summary>Marks the body read and returns its fetch handle, for a JavaScript-side reader.</summary>
    internal int ClaimId()
    {
        Claim();
        return Id;
    }

    protected override async Task<string> ReadStringCoreAsync(CancellationToken cancellationToken)
    {
        using var abort = BrowserAbortSignal.From(cancellationToken);
        var result = await FetchInterop.Text(Id, abort.Id).ConfigureAwait(false);
        return BrowserFetchClient.Check.String(result, cancellationToken);
    }

    protected override async Task<byte[]> ReadBytesCoreAsync(CancellationToken cancellationToken)
    {
        using var abort = BrowserAbortSignal.From(cancellationToken);
        var result = await FetchInterop.Bytes(Id, abort.Id).ConfigureAwait(false);
        return BrowserFetchClient.Check.Bytes(result, cancellationToken);
    }

    protected override Task<Stream> OpenStreamCoreAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Stream stream = FetchInterop.OpenReader(Id) == 0 ? new MemoryStream(Array.Empty<byte>(), writable: false) : new BodyStream(this);
        return Task.FromResult(stream);
    }

    protected override void Dispose(bool disposing)
    {
        if (!closed)
        {
            closed = true;
            FetchInterop.Close(id);
        }

        base.Dispose(disposing);
    }

    private int Id
    {
        get
        {
            ObjectDisposedException.ThrowIf(closed, this);
            return id;
        }
    }

    /// <summary>The body as a stream: each read fills the caller's buffer in place.</summary>
    private sealed class BodyStream : Stream
    {
        private readonly BrowserFetchBody body;

        public BodyStream(BrowserFetchBody body)
        {
            this.body = body;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException("A browser response body can only be read asynchronously: use ReadAsync.");

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadCoreAsync(new ArraySegment<byte>(buffer, offset, count), cancellationToken);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (System.Runtime.InteropServices.MemoryMarshal.TryGetArray<byte>(buffer, out var segment))
            {
                return await ReadCoreAsync(segment, cancellationToken).ConfigureAwait(false);
            }

            var temporary = new byte[buffer.Length];
            var read = await ReadCoreAsync(new ArraySegment<byte>(temporary), cancellationToken).ConfigureAwait(false);
            temporary.AsSpan(0, read).CopyTo(buffer.Span);
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                body.Dispose();
            }

            base.Dispose(disposing);
        }

        private async Task<int> ReadCoreAsync(ArraySegment<byte> segment, CancellationToken cancellationToken)
        {
            if (segment.Count == 0)
            {
                return 0;
            }

            using var abort = BrowserAbortSignal.From(cancellationToken);
            var read = await FetchInterop.ReadInto(body.Id, segment, abort.Id).ConfigureAwait(false);
            BrowserFetchClient.Check.ThrowIfError(read, cancellationToken);
            return read;
        }
    }
}
