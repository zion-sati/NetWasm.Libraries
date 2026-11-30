// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using Microsoft.CodeAnalysis;

namespace NetWasm.Microsoft.Extensions.DependencyInjection.Generator;

/// <summary>Adds one generated source file to the compilation.</summary>
/// <remarks>
/// Generated code names the types the application registers and requests, and an application may register a type it
/// marks obsolete, under any diagnostic id, suppressing the warning where it registers it. Each generated file
/// disables warnings, so the code the generator writes for that registration never raises them again and fails a
/// build the application's own code compiles cleanly. Errors still report.
/// </remarks>
internal static class GeneratedSourceFile
{
    private const string Header = "#pragma warning disable\n";

    public static void Add(SourceProductionContext context, string hintName, string source) =>
        context.AddSource(hintName, Header + source);
}
