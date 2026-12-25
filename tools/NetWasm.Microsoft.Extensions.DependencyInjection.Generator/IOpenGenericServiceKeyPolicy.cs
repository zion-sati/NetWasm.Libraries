// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

namespace NetWasm.Microsoft.Extensions.DependencyInjection.Generator;

/// <summary>Decides whether an open-generic registration under one key serves a request under another.</summary>
internal interface IOpenGenericServiceKeyPolicy
{
    bool Matches(string? templateKey, string? requestKey);
}
