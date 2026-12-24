// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.Browser.Interop;

namespace NetWasm.Browser;

/// <summary>The system clipboard (<c>navigator.clipboard</c>).</summary>
/// <remarks>
/// Use <see cref="Default"/> where code should be testable (pass it as an <see cref="IClipboard"/>), and the static
/// members where it need not be. Call from a user gesture, such as a click handler, within a few seconds of it.
/// </remarks>
public static partial class Clipboard
{
    private const string Module = "NetWasm.Browser.clipboard";

    /// <summary>The system clipboard.</summary>
    public static IClipboard Default { get; } = new Current();

    /// <inheritdoc cref="IClipboard.IsSupported"/>
    public static bool IsSupported => Default.IsSupported;

    /// <inheritdoc cref="IClipboard.SetTextAsync"/>
    public static Task SetTextAsync(string text, CancellationToken cancellationToken = default) =>
        Default.SetTextAsync(text, cancellationToken);

    /// <inheritdoc cref="IClipboard.GetTextAsync"/>
    public static Task<string> GetTextAsync(CancellationToken cancellationToken = default) => Default.GetTextAsync(cancellationToken);

    /// <inheritdoc cref="IClipboard.SetHtmlAsync"/>
    public static Task SetHtmlAsync(string html, string? plainText = null, CancellationToken cancellationToken = default) =>
        Default.SetHtmlAsync(html, plainText, cancellationToken);

    /// <inheritdoc cref="IClipboard.GetHtmlAsync"/>
    public static Task<string?> GetHtmlAsync(CancellationToken cancellationToken = default) => Default.GetHtmlAsync(cancellationToken);

    /// <inheritdoc cref="IClipboard.GetImageAsync"/>
    public static Task<byte[]?> GetImageAsync(CancellationToken cancellationToken = default) => Default.GetImageAsync(cancellationToken);

    /// <inheritdoc cref="IClipboard.SetImageAsync"/>
    public static Task SetImageAsync(byte[] png, CancellationToken cancellationToken = default) =>
        Default.SetImageAsync(png, cancellationToken);

    [JSImport("supported", Module)] private static partial int Supported();
    [JSImport("writeText", Module)] private static partial Task<int> WriteText(string text);
    [JSImport("readText", Module)] private static partial Task<int> ReadText();
    [JSImport("writeHtml", Module)] private static partial Task<int> WriteHtml(string html, string text);
    [JSImport("writeImage", Module)] private static partial Task<int> WriteImage(byte[] png);
    [JSImport("readHtml", Module)] private static partial Task<int> ReadHtml();
    [JSImport("readImage", Module)] private static partial Task<int> ReadImage();

    private sealed class Current : IClipboard
    {
        public bool IsSupported => Supported() != 0;

        public async Task SetTextAsync(string text, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(text);
            Require(cancellationToken);
            BrowserResult.Drop(await WriteText(text).ConfigureAwait(false), cancellationToken);
        }

        public async Task<string> GetTextAsync(CancellationToken cancellationToken = default)
        {
            Require(cancellationToken);
            return BrowserResult.TakeString(await ReadText().ConfigureAwait(false), cancellationToken);
        }

        public async Task SetHtmlAsync(string html, string? plainText = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(html);
            Require(cancellationToken);
            BrowserResult.Drop(await WriteHtml(html, plainText ?? html).ConfigureAwait(false), cancellationToken);
        }

        public async Task SetImageAsync(byte[] png, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(png);
            Require(cancellationToken);
            BrowserResult.Drop(await WriteImage(png).ConfigureAwait(false), cancellationToken);
        }

        public async Task<string?> GetHtmlAsync(CancellationToken cancellationToken = default)
        {
            Require(cancellationToken);
            return BrowserResult.TakeNullableString(await ReadHtml().ConfigureAwait(false), cancellationToken);
        }

        public async Task<byte[]?> GetImageAsync(CancellationToken cancellationToken = default)
        {
            Require(cancellationToken);
            var result = await ReadImage().ConfigureAwait(false);
            return result == 0 ? null : BrowserResult.TakeBytes(result, cancellationToken);
        }

        private void Require(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsSupported)
            {
                throw new PlatformNotSupportedException("There is no clipboard here: it is available in pages on HTTPS or localhost, not in workers.");
            }
        }
    }
}
