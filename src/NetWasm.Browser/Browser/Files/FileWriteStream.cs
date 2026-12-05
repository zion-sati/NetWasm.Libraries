// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.Browser.Interop;

namespace NetWasm.Browser;

/// <summary>Writes a file in pieces: into the save dialog's file, or into browser memory for a download.
/// <c>DisposeAsync</c> finishes the file; disposing synchronously finishes it without waiting.</summary>
internal sealed class FileWriteStream : Stream
{
    private readonly int id;
    private long length;
    private bool closed;

    public FileWriteStream(int id)
    {
        this.id = id;
    }

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => !closed;

    public override long Length => length;

    public override long Position
    {
        get => length;
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException("A browser file is written asynchronously: use WriteAsync.");

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteCoreAsync(new ArraySegment<byte>(buffer, offset, count), cancellationToken);

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (System.Runtime.InteropServices.MemoryMarshal.TryGetArray(buffer, out var segment))
        {
            await WriteCoreAsync(segment, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await WriteCoreAsync(new ArraySegment<byte>(buffer.ToArray()), cancellationToken).ConfigureAwait(false);
        }
    }

    public override async ValueTask DisposeAsync()
    {
        if (!closed)
        {
            closed = true;
            BrowserResult.Drop(await FilesInterop.CloseWriter(id, commit: true).ConfigureAwait(false));
        }

        await base.DisposeAsync().ConfigureAwait(false);
    }

    protected override void Dispose(bool disposing)
    {
        if (!closed)
        {
            closed = true;
            _ = FilesInterop.CloseWriter(id, commit: true);
        }

        base.Dispose(disposing);
    }

    private async Task WriteCoreAsync(ArraySegment<byte> segment, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (segment.Count == 0)
        {
            return;
        }

        BrowserResult.ThrowIfError(await FilesInterop.WriteChunk(id, segment).ConfigureAwait(false), cancellationToken);
        length += segment.Count;
    }
}
