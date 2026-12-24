// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

namespace NetWasm.Extensions.Generators;

/// <summary>The family a project's generated code is written for, or why there is no one family.</summary>
internal sealed record LibraryFamilyReading(LibraryFamily Family, string? Conflict);
