// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.Browser.Interop;

namespace NetWasm.Browser;

/// <summary>A file still in the browser (a <c>File</c> in the handle table), read on demand.</summary>
internal sealed class PickedFile : BrowserFile
{
    private readonly BrowserHandle handle;

    public PickedFile(int id)
    {
        handle = new BrowserHandle(id);
        Name = FilesInterop.Name(id);
        ContentType = FilesInterop.Type(id);
        Size = (long)FilesInterop.Size(id);
        LastModified = DateTimeOffset.FromUnixTimeMilliseconds((long)FilesInterop.LastModified(id));
    }

    public override string Name { get; }

    public override long Size { get; }

    public override string ContentType { get; }

    public override DateTimeOffset LastModified { get; }

    internal int Id
    {
        get
        {
            handle.ThrowIfDisposed();
            return handle.Id;
        }
    }

    public override Stream OpenReadStream() => new BlobStream(this);

    public override async Task<byte[]> ReadAllBytesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return BrowserResult.TakeBytes(await FilesInterop.ReadAll(Id).ConfigureAwait(false), cancellationToken);
    }

    public override async Task<string> ReadAllTextAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return BrowserResult.TakeString(await FilesInterop.ReadText(Id).ConfigureAwait(false), cancellationToken);
    }

    protected override void Dispose(bool disposing)
    {
        handle.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>The file as a seekable stream: each read fills the caller's buffer from a slice of the file.</summary>
    private sealed class BlobStream : Stream
    {
        private readonly PickedFile file;
        private long position;

        public BlobStream(PickedFile file)
        {
            this.file = file;
        }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => file.Size;

        public override long Position
        {
            get => position;
            set
            {
                ArgumentOutOfRangeException.ThrowIfNegative(value);
                position = value;
            }
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException("A browser file can only be read asynchronously: use ReadAsync.");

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

        public override long Seek(long offset, SeekOrigin origin)
        {
            Position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => position + offset,
                SeekOrigin.End => file.Size + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin)),
            };
            return position;
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private async Task<int> ReadCoreAsync(ArraySegment<byte> segment, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (segment.Count == 0 || position >= file.Size)
            {
                return 0;
            }

            var read = await FilesInterop.ReadSlice(file.Id, position, segment).ConfigureAwait(false);
            BrowserResult.ThrowIfError(read, cancellationToken);
            position += read;
            return read;
        }
    }
}
