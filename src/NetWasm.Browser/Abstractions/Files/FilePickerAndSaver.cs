// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace NetWasm.Browser;

/// <summary>Options for <see cref="IFilePicker"/>.</summary>
public sealed class FilePickOptions
{
    /// <summary>File types to offer, as an <c>&lt;input accept&gt;</c> takes them: extensions such as <c>.csv</c> and
    /// MIME types such as <c>image/*</c>. Empty offers every file.</summary>
    public IList<string> Accept { get; } = new List<string>();
}

/// <summary>Lets the user pick files. The browser implementation is <c>FilePicker.Default</c>; tests pass a fake.</summary>
/// <remarks>Call from a user gesture, such as a click handler, within a few seconds of it; browsers refuse otherwise.
/// Pages only.</remarks>
public interface IFilePicker
{
    /// <summary>Whether this realm can show a file picker (pages can, workers cannot).</summary>
    bool IsSupported { get; }

    /// <summary>Lets the user pick one file; <see langword="null"/> when they cancel.</summary>
    Task<BrowserFile?> PickAsync(FilePickOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Lets the user pick any number of files; empty when they cancel.</summary>
    Task<IReadOnlyList<BrowserFile>> PickMultipleAsync(FilePickOptions? options = null, CancellationToken cancellationToken = default);
}

/// <summary>How a file was saved.</summary>
public enum FileSaveMethod
{
    /// <summary>Nothing was saved: the user cancelled the save dialog.</summary>
    None = 0,

    /// <summary>Through the browser's save dialog (<c>showSaveFilePicker</c>), where the browser has one.</summary>
    Picker = 1,

    /// <summary>As a download.</summary>
    Download = 2,
}

/// <summary>Options for <see cref="IFileSaver"/>.</summary>
public sealed class FileSaveOptions
{
    /// <summary>The MIME type of the content.</summary>
    public string ContentType { get; set; } = "application/octet-stream";

    /// <summary>Whether to use the browser's save dialog where it has one (Chromium-based browsers); otherwise, and
    /// always when this is <see langword="false"/>, the file is downloaded.</summary>
    public bool UsePicker { get; set; } = true;
}

/// <summary>Saves files for the user: through the browser's save dialog where there is one, otherwise as a
/// download. The browser implementation is <c>FileSaver.Default</c>; tests pass a fake.</summary>
/// <remarks>Call from a user gesture when the save dialog may be used. Pages only.</remarks>
public interface IFileSaver
{
    /// <summary>Whether this realm can save files (pages can, workers cannot).</summary>
    bool IsSupported { get; }

    /// <summary>Saves <paramref name="content"/>; returns how, or <see cref="FileSaveMethod.None"/> when the user
    /// cancelled.</summary>
    Task<FileSaveMethod> SaveAsync(string suggestedName, byte[] content, FileSaveOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>Opens a stream to write a file in pieces, for content too large to hold at once; <see langword="null"/>
    /// when the user cancelled. Write with <c>WriteAsync</c>, then <c>DisposeAsync</c> to finish the file. A downloaded
    /// file is assembled in browser memory and downloaded when the stream is disposed.</summary>
    Task<Stream?> OpenWriteAsync(string suggestedName, FileSaveOptions? options = null, CancellationToken cancellationToken = default);
}
