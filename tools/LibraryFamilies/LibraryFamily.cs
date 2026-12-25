// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

namespace NetWasm.Extensions.Generators;

/// <summary>
/// The names one family of the ported libraries uses. Both families are built from one source: the drop-in family keeps
/// Microsoft's names, the mirror has its own.
/// </summary>
internal sealed record LibraryFamily(string RootNamespace, string PackagePrefix)
{
    internal static LibraryFamily DropIn { get; } = new("Microsoft.Extensions", "NetWasm.Microsoft.Extensions");

    internal static LibraryFamily Mirror { get; } = new("NetWasm.Extensions", "NetWasm.Extensions");
}
