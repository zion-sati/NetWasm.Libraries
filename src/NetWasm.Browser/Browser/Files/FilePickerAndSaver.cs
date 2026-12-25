// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.Browser.Interop;

namespace NetWasm.Browser;

/// <summary>Lets the user pick files.</summary>
/// <remarks>Use <see cref="Default"/> where code should be testable (pass it as an <see cref="IFilePicker"/>), and the
/// static members where it need not be. Call from a user gesture, such as a click handler.</remarks>
public static class FilePicker
{
    /// <summary>The browser's file chooser.</summary>
    public static IFilePicker Default { get; } = new Current();

    /// <inheritdoc cref="IFilePicker.IsSupported"/>
    public static bool IsSupported => Default.IsSupported;

    /// <inheritdoc cref="IFilePicker.PickAsync"/>
    public static Task<BrowserFile?> PickAsync(FilePickOptions? options = null, CancellationToken cancellationToken = default) =>
        Default.PickAsync(options, cancellationToken);

    /// <inheritdoc cref="IFilePicker.PickMultipleAsync"/>
    public static Task<IReadOnlyList<BrowserFile>> PickMultipleAsync(FilePickOptions? options = null, CancellationToken cancellationToken = default) =>
        Default.PickMultipleAsync(options, cancellationToken);

    private sealed class Current : IFilePicker
    {
        public bool IsSupported => FilesInterop.Supported() != 0;

        public async Task<BrowserFile?> PickAsync(FilePickOptions? options = null, CancellationToken cancellationToken = default)
        {
            var files = await PickCoreAsync(multiple: false, options, cancellationToken).ConfigureAwait(false);
            return files.Count == 0 ? null : files[0];
        }

        public Task<IReadOnlyList<BrowserFile>> PickMultipleAsync(FilePickOptions? options = null, CancellationToken cancellationToken = default) =>
            PickCoreAsync(multiple: true, options, cancellationToken);

        private async Task<IReadOnlyList<BrowserFile>> PickCoreAsync(bool multiple, FilePickOptions? options, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsSupported)
            {
                throw new PlatformNotSupportedException("File pickers need a page: there is no document here.");
            }

            var accept = options is null || options.Accept.Count == 0 ? string.Empty : string.Join(",", options.Accept);
            int result;
            using (var abort = BrowserAbortSignal.From(cancellationToken))
            {
                result = await FilesInterop.Pick(multiple, accept, abort.Id).ConfigureAwait(false);
            }

            return BrowserFiles.Wrap(BrowserResult.TakeDoubles(result, cancellationToken));
        }
    }
}

/// <summary>Saves files for the user: through the browser's save dialog where there is one, otherwise as a
/// download.</summary>
/// <remarks>Use <see cref="Default"/> where code should be testable (pass it as an <see cref="IFileSaver"/>), and the
/// static members where it need not be.</remarks>
public static class FileSaver
{
    /// <summary>The browser's save dialog or downloads.</summary>
    public static IFileSaver Default { get; } = new Current();

    /// <inheritdoc cref="IFileSaver.IsSupported"/>
    public static bool IsSupported => Default.IsSupported;

    /// <inheritdoc cref="IFileSaver.SaveAsync"/>
    public static Task<FileSaveMethod> SaveAsync(string suggestedName, byte[] content, FileSaveOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Default.SaveAsync(suggestedName, content, options, cancellationToken);

    /// <inheritdoc cref="IFileSaver.OpenWriteAsync"/>
    public static Task<Stream?> OpenWriteAsync(string suggestedName, FileSaveOptions? options = null, CancellationToken cancellationToken = default) =>
        Default.OpenWriteAsync(suggestedName, options, cancellationToken);

    private sealed class Current : IFileSaver
    {
        public bool IsSupported => FilesInterop.Supported() != 0;

        public async Task<FileSaveMethod> SaveAsync(string suggestedName, byte[] content, FileSaveOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(suggestedName);
            ArgumentNullException.ThrowIfNull(content);
            Require(cancellationToken);
            options ??= new FileSaveOptions();
            var result = await FilesInterop.Save(suggestedName, content, options.ContentType, options.UsePicker).ConfigureAwait(false);
            return (FileSaveMethod)BrowserResult.TakeInt32(result, cancellationToken);
        }

        public async Task<Stream?> OpenWriteAsync(string suggestedName, FileSaveOptions? options = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(suggestedName);
            Require(cancellationToken);
            options ??= new FileSaveOptions();
            var opened = BrowserResult.TakeDoubles(
                await FilesInterop.OpenWriter(suggestedName, options.ContentType, options.UsePicker).ConfigureAwait(false), cancellationToken);
            return opened[0] == 0 ? null : new FileWriteStream((int)opened[0]);
        }

        private void Require(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsSupported)
            {
                throw new PlatformNotSupportedException("Saving files needs a page: there is no document here.");
            }
        }
    }
}

/// <summary>Files from other sources, such as a drop or a paste.</summary>
public static class BrowserFiles
{
    /// <summary>The files of a <c>DataTransfer</c>: a <c>drop</c> event's <c>dataTransfer</c> or a <c>paste</c> event's
    /// <c>clipboardData</c>, handed over as a <see cref="JSObject"/>. Call it before the first await, since the browser
    /// empties the data when the event ends; the files stay readable. Dispose each file when done.</summary>
    public static IReadOnlyList<BrowserFile> FromDataTransfer(JSObject dataTransfer)
    {
        ArgumentNullException.ThrowIfNull(dataTransfer);
        return Wrap(FilesInterop.FromDataTransfer(dataTransfer));
    }

    /// <summary>
    /// A JavaScript <c>File</c> (or <c>Blob</c>) as a <see cref="BrowserFile"/>: one a JavaScript library, an input of
    /// your own or a message handed over. Throws <see cref="ArgumentException"/> for anything else. Dispose it when
    /// done.
    /// </summary>
    public static BrowserFile FromJSObject(JSObject file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var id = FilesInterop.FromFile(file);
        if (id == 0)
        {
            throw new ArgumentException("The object is not a File or Blob.", nameof(file));
        }

        return new PickedFile(id);
    }

    /// <summary>
    /// The JavaScript <c>File</c> behind a picked or dropped file, to hand to a JavaScript library or to post over a
    /// message channel of your own (browsers copy a file into a message without reading it); the receiver wraps it
    /// with <see cref="FromJSObject"/>. NetWasm's generated worker operations cannot carry a <see cref="JSObject"/>
    /// (NWSDK081). Throws <see cref="ArgumentException"/> for a file made with <see cref="BrowserFile.FromBytes"/>,
    /// which lives in .NET memory.
    /// </summary>
    public static JSObject ToJSObject(BrowserFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file is not PickedFile picked)
        {
            throw new ArgumentException("Only files from the browser (picked, dropped or received) have a JavaScript File.", nameof(file));
        }

        return FilesInterop.ToFile(picked.Id) ?? throw new ObjectDisposedException(nameof(BrowserFile));
    }

    /// <summary>
    /// Offers a picked or dropped file to the app's workers: pass <see cref="BrowserFileShare.Token"/> to a worker
    /// operation (it's a string), and the worker gets the file with <see cref="ReceiveAsync"/>. The browser copies the
    /// file into the worker without reading it. Dispose the share once the worker has the file. Works between any
    /// pages and workers of the same origin (through a <c>BroadcastChannel</c>); throws
    /// <see cref="PlatformNotSupportedException"/> where there is none, and <see cref="ArgumentException"/> for a file
    /// made with <see cref="BrowserFile.FromBytes"/>, which lives in .NET memory.
    /// </summary>
    public static BrowserFileShare Share(BrowserFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file is not PickedFile picked)
        {
            throw new ArgumentException("Only files from the browser (picked, dropped or received) can be shared.", nameof(file));
        }

        var id = FilesInterop.Share(picked.Id);
        if (id == 0)
        {
            throw new PlatformNotSupportedException("This realm has no BroadcastChannel to share a file through.");
        }

        return new BrowserFileShare(id, FilesInterop.ShareToken(id));
    }

    /// <summary>
    /// The file shared under <paramref name="token"/> by <see cref="Share"/> in another page or worker of this origin.
    /// Waits until the sharer answers, so pass a <paramref name="cancellationToken"/> with a timeout. Dispose the
    /// file when done.
    /// </summary>
    public static async Task<BrowserFile> ReceiveAsync(string token, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(token);
        using var abort = BrowserAbortSignal.From(cancellationToken);
        var id = BrowserResult.TakeInt32(await FilesInterop.Receive(token, abort.Id).ConfigureAwait(false), cancellationToken);
        return new PickedFile(id);
    }

    internal static IReadOnlyList<BrowserFile> Wrap(double[] ids)
    {
        var files = new BrowserFile[ids.Length];
        for (var i = 0; i < ids.Length; i++)
        {
            files[i] = new PickedFile((int)ids[i]);
        }

        return files;
    }
}

/// <summary>A file offered to other realms by <see cref="BrowserFiles.Share"/>; disposing it stops the offer.</summary>
public sealed class BrowserFileShare : IDisposable
{
    private readonly BrowserHandle handle;

    internal BrowserFileShare(int id, string token)
    {
        handle = new BrowserHandle(id);
        Token = token;
    }

    /// <summary>What the receiver passes to <see cref="BrowserFiles.ReceiveAsync"/>.</summary>
    public string Token { get; }

    /// <summary>Stops offering the file.</summary>
    public void Dispose()
    {
        if (!handle.IsDisposed)
        {
            FilesInterop.StopSharing(handle.Id);
            handle.Dispose();
        }
    }
}
