// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.Browser.Interop;

namespace NetWasm.Browser;

/// <summary>The origin's storage as a whole (<c>navigator.storage</c>), in pages and workers.</summary>
/// <remarks>Use <see cref="Default"/> where code should be testable (pass it as an <see cref="IStorageManager"/>), and
/// the static members where it need not be.</remarks>
public static partial class StorageManager
{
    private const string Module = "NetWasm.Browser.storage";

    /// <summary>The origin's storage manager.</summary>
    public static IStorageManager Default { get; } = new Current();

    /// <inheritdoc cref="IStorageManager.IsSupported"/>
    public static bool IsSupported => Default.IsSupported;

    /// <inheritdoc cref="IStorageManager.EstimateAsync"/>
    public static Task<StorageEstimate> EstimateAsync(CancellationToken cancellationToken = default) => Default.EstimateAsync(cancellationToken);

    /// <inheritdoc cref="IStorageManager.PersistAsync"/>
    public static Task<bool> PersistAsync(CancellationToken cancellationToken = default) => Default.PersistAsync(cancellationToken);

    /// <inheritdoc cref="IStorageManager.IsPersistedAsync"/>
    public static Task<bool> IsPersistedAsync(CancellationToken cancellationToken = default) => Default.IsPersistedAsync(cancellationToken);

    [JSImport("managerSupported", Module)] private static partial int Supported();
    [JSImport("estimate", Module)] private static partial Task<int> Estimate();
    [JSImport("persist", Module)] private static partial Task<int> Persist();
    [JSImport("persisted", Module)] private static partial Task<int> Persisted();

    private sealed class Current : IStorageManager
    {
        public bool IsSupported => Supported() != 0;

        public async Task<StorageEstimate> EstimateAsync(CancellationToken cancellationToken = default)
        {
            Require(cancellationToken);
            var values = BrowserResult.TakeDoubles(await Estimate().ConfigureAwait(false), cancellationToken);
            return new StorageEstimate((long)values[0], (long)values[1]);
        }

        public async Task<bool> PersistAsync(CancellationToken cancellationToken = default)
        {
            Require(cancellationToken);
            return BrowserResult.TakeInt32(await Persist().ConfigureAwait(false), cancellationToken) != 0;
        }

        public async Task<bool> IsPersistedAsync(CancellationToken cancellationToken = default)
        {
            Require(cancellationToken);
            return BrowserResult.TakeInt32(await Persisted().ConfigureAwait(false), cancellationToken) != 0;
        }

        private void Require(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsSupported)
            {
                throw new PlatformNotSupportedException("There is no storage manager (navigator.storage) here.");
            }
        }
    }
}
