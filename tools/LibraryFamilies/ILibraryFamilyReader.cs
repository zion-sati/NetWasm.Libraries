// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using Microsoft.CodeAnalysis;

namespace NetWasm.Extensions.Generators;

/// <summary>Reads which family of the ported libraries a project references.</summary>
internal interface ILibraryFamilyReader
{
    LibraryFamilyReading Read(Compilation compilation);
}
