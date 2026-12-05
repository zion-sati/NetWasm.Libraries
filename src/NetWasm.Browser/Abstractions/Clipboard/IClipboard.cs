// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Threading;
using System.Threading.Tasks;

namespace NetWasm.Browser;

/// <summary>The system clipboard (<c>navigator.clipboard</c>). The browser implementation is <c>Clipboard.Default</c>;
/// tests pass a fake.</summary>
/// <remarks>
/// Browsers allow clipboard access only from a user gesture, such as a click handler, within a few seconds of it;
/// otherwise the call throws <see cref="System.UnauthorizedAccessException"/>. Workers have no clipboard.
/// </remarks>
public interface IClipboard
{
    /// <summary>Whether this realm has a clipboard (pages do, workers do not).</summary>
    bool IsSupported { get; }

    /// <summary>Writes plain text.</summary>
    Task SetTextAsync(string text, CancellationToken cancellationToken = default);

    /// <summary>Reads plain text; empty when the clipboard holds none.</summary>
    Task<string> GetTextAsync(CancellationToken cancellationToken = default);

    /// <summary>Writes HTML, with a plain-text alternative for targets that take only text.</summary>
    Task SetHtmlAsync(string html, string? plainText = null, CancellationToken cancellationToken = default);

    /// <summary>Writes a PNG image.</summary>
    Task SetImageAsync(byte[] png, CancellationToken cancellationToken = default);

    /// <summary>Reads HTML; <see langword="null"/> when the clipboard holds none. Browsers may sanitize what they
    /// return (Chromium wraps it in a document fragment, for example).</summary>
    Task<string?> GetHtmlAsync(CancellationToken cancellationToken = default);

    /// <summary>Reads a PNG image; <see langword="null"/> when the clipboard holds none. Browsers may re-encode it.</summary>
    Task<byte[]?> GetImageAsync(CancellationToken cancellationToken = default);
}
