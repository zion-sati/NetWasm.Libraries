// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NetWasm.Browser;

/// <summary>A file the user picked or dropped, or an in-memory file for tests (<see cref="FromBytes"/>). Dispose it
/// to release it.</summary>
public abstract class BrowserFile : IDisposable
{
    /// <summary>The file name, without a path.</summary>
    public abstract string Name { get; }

    /// <summary>The size in bytes.</summary>
    public abstract long Size { get; }

    /// <summary>The MIME type the browser guessed; empty when unknown.</summary>
    public abstract string ContentType { get; }

    /// <summary>When the file was last modified.</summary>
    public abstract DateTimeOffset LastModified { get; }

    /// <summary>An in-memory file, for tests and fakes.</summary>
    public static BrowserFile FromBytes(string name, byte[] content, string contentType = "application/octet-stream",
        DateTimeOffset? lastModified = null)
    {
        Guard.NotNull(name, nameof(name));
        Guard.NotNull(content, nameof(content));
        Guard.NotNull(contentType, nameof(contentType));
        return new MemoryFile(name, content, contentType, lastModified ?? DateTimeOffset.UnixEpoch);
    }

    /// <summary>Opens the file for reading. A browser file is read asynchronously (<c>ReadAsync</c>); it can seek.</summary>
    public abstract Stream OpenReadStream();

    /// <summary>Reads the whole file.</summary>
    public abstract Task<byte[]> ReadAllBytesAsync(CancellationToken cancellationToken = default);

    /// <summary>Reads the whole file as UTF-8 text.</summary>
    public virtual async Task<string> ReadAllTextAsync(CancellationToken cancellationToken = default) =>
        Encoding.UTF8.GetString(await ReadAllBytesAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>Releases the file.</summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases what the file holds.</summary>
    protected virtual void Dispose(bool disposing)
    {
    }

    private sealed class MemoryFile : BrowserFile
    {
        private readonly byte[] content;

        public MemoryFile(string name, byte[] content, string contentType, DateTimeOffset lastModified)
        {
            Name = name;
            this.content = content;
            ContentType = contentType;
            LastModified = lastModified;
        }

        public override string Name { get; }

        public override long Size => content.Length;

        public override string ContentType { get; }

        public override DateTimeOffset LastModified { get; }

        public override Stream OpenReadStream() => new MemoryStream(content, writable: false);

        public override Task<byte[]> ReadAllBytesAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(content);
        }
    }
}
