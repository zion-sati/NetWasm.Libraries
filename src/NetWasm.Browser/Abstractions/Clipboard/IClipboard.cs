// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Threading;
using System.Threading.Tasks;

namespace NetWasm.Browser;

/// <summary>The system clipboard (<c>navigator.clipboard</c>). The browser implementation is <c>Clipboard.Default</c>;
/// tests pass a fake.</summary>
/// <remarks>
/// Browsers allow clipboard access only from a user gesture, such as a click handler, within a few seconds of it;
/// otherwise the call throws <see cref="System.UnauthorizedAccessException"/>. Workers have no clipboard, and neither
/// do pages outside a secure context (HTTPS or localhost); there every call throws
/// <see cref="System.PlatformNotSupportedException"/>.
/// A cancellation token is checked before a call reaches the browser. A call the browser has started, such as one
/// waiting for the user's permission, runs to its end.
/// </remarks>
public interface IClipboard
{
    /// <summary>Whether this realm has a clipboard (pages in a secure context do, workers do not).</summary>
    bool IsSupported { get; }

    /// <summary>Writes plain text, replacing everything on the clipboard.</summary>
    Task SetTextAsync(string text, CancellationToken cancellationToken = default);

    /// <summary>Reads plain text; empty when the clipboard holds none.</summary>
    Task<string> GetTextAsync(CancellationToken cancellationToken = default);

    /// <summary>Writes HTML, with a plain-text alternative for targets that take only text, replacing everything on the
    /// clipboard.</summary>
    /// <param name="html">The HTML.</param>
    /// <param name="plainText">What a plain-text target pastes. Without it that is <paramref name="html"/> itself, tags
    /// included.</param>
    /// <param name="cancellationToken">Checked before the write starts.</param>
    Task SetHtmlAsync(string html, string? plainText = null, CancellationToken cancellationToken = default);

    /// <summary>Writes a PNG image, replacing everything on the clipboard. A browser may refuse
    /// bytes that are not a PNG, with a <see cref="BrowserException"/> or, in WebKit, a
    /// <see cref="System.UnauthorizedAccessException"/>.</summary>
    Task SetImageAsync(byte[] png, CancellationToken cancellationToken = default);

    /// <summary>Reads HTML; <see langword="null"/> when the clipboard holds none. Browsers may sanitize what they
    /// return or wrap it in a document. It can come from any app, so treat it as untrusted.</summary>
    Task<string?> GetHtmlAsync(CancellationToken cancellationToken = default);

    /// <summary>Reads a PNG image; <see langword="null"/> when the clipboard holds none. Browsers may re-encode it.</summary>
    Task<byte[]?> GetImageAsync(CancellationToken cancellationToken = default);
}
