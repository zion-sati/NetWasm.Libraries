// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Diagnostics.CodeAnalysis;

namespace NetWasm.Extensions.Options;

// The factory creates the options object from its type parameter. Trimming a .NET application keeps that constructor
// where generated activation names the closed factory, because the parameter asks for it.
public partial class OptionsFactory<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] TOptions>;
