// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Threading;
using System.Threading.Tasks;

namespace NetWasm.Browser;

/// <summary>How much storage the origin uses and may use (<c>navigator.storage.estimate()</c>).</summary>
public readonly struct StorageEstimate
{
    /// <summary>An estimate.</summary>
    public StorageEstimate(long usage, long quota)
    {
        Usage = usage;
        Quota = quota;
    }

    /// <summary>Bytes in use.</summary>
    public long Usage { get; }

    /// <summary>Bytes the origin may use.</summary>
    public long Quota { get; }
}

/// <summary>The origin's storage as a whole (<c>navigator.storage</c>), in pages and workers. The browser
/// implementation is <c>StorageManager.Default</c>; tests pass a fake.</summary>
public interface IStorageManager
{
    /// <summary>Whether this realm has a storage manager.</summary>
    bool IsSupported { get; }

    /// <summary>How much storage the origin uses and may use.</summary>
    Task<StorageEstimate> EstimateAsync(CancellationToken cancellationToken = default);

    /// <summary>Asks the browser not to evict the origin's storage under pressure; returns whether it agreed.</summary>
    Task<bool> PersistAsync(CancellationToken cancellationToken = default);

    /// <summary>Whether the origin's storage is persistent.</summary>
    Task<bool> IsPersistedAsync(CancellationToken cancellationToken = default);
}
