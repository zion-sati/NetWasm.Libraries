// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using Microsoft.CodeAnalysis;

namespace NetWasm.Extensions.Generators;

/// <inheritdoc cref="ILibraryFamilyReader"/>
internal sealed class LibraryFamilyReader : ILibraryFamilyReader
{
    /// <summary>The diagnostic both generators report for a project that references both families.</summary>
    internal const string ConflictCode = "NWDI023";

    // Every library that ships a generator depends on the dependency-injection abstractions, and only the ports declare
    // this type: Microsoft's own packages beside a mirror are no conflict.
    private const string PortOnlyType = ".DependencyInjection.IGeneratedActivator";

    public LibraryFamilyReading Read(Compilation compilation)
    {
        if (compilation is null)
        {
            throw new ArgumentNullException(nameof(compilation));
        }

        var dropIn = FindPort(compilation, LibraryFamily.DropIn);
        var mirror = FindPort(compilation, LibraryFamily.Mirror);
        if (mirror is null)
        {
            return new LibraryFamilyReading(LibraryFamily.DropIn, Conflict: null);
        }

        return new LibraryFamilyReading(
            LibraryFamily.Mirror,
            dropIn is null
                ? null
                : $"The project references both families of the NetWasm libraries: {Describe(LibraryFamily.DropIn, dropIn)} and " +
                  $"{Describe(LibraryFamily.Mirror, mirror)}. Generated code is written for one: reference the packages of one family, " +
                  "directly and through other packages.");
    }

    private static IAssemblySymbol? FindPort(Compilation compilation, LibraryFamily family) =>
        compilation.GetTypesByMetadataName(family.RootNamespace + PortOnlyType).FirstOrDefault()?.ContainingAssembly;

    private static string Describe(LibraryFamily family, IAssemblySymbol assembly) =>
        $"{family.PackagePrefix}.* (assembly {assembly.Name} {assembly.Identity.Version})";
}
