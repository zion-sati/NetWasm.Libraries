// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using NetWasm.Extensions.Generators;

namespace NetWasm.Microsoft.Extensions.DependencyInjection.Generator;

/// <summary>Composes the generator feature's policy collaborators at one boundary.</summary>
internal static class GeneratorComposition
{
    internal static IActivationModelBuilder CreateActivationModelBuilder(LibraryFamily family) =>
        new ActivationModelBuilder(new DependencyInjectionNames(family), new ConstructorSelector(), new OptionalDefaultExpressionFormatter());

    internal static IActivationManifestEmitter CreateActivationManifestEmitter(LibraryFamily family) =>
        new ActivationManifestEmitter(
            new DependencyInjectionNames(family),
            new ActivationDescriptorLocator(),
            new GeneratedSequenceSourceEmitter());

    internal static IActivationSourceEmitter CreateActivationSourceEmitter(LibraryFamily family) =>
        new ActivationSourceEmitter(new DependencyInjectionNames(family), new GeneratedCallSiteBuilder());

    internal static GeneratedActivationSourcePipeline CreateActivationSourcePipeline(LibraryFamily family) =>
        new(
            new RegistrationSyntaxAdapter(),
            CreateActivationModelBuilder(family),
            CreateActivationSourceEmitter(family),
            CreateActivationManifestEmitter(family));

    internal static IOpenGenericActivationClosurePlanner CreateOpenGenericActivationClosurePlanner(LibraryFamily family) =>
        new OpenGenericActivationClosurePlanner(new DependencyInjectionNames(family), CreateOpenGenericServiceKeyPolicy(family));

    internal static IOpenGenericServiceKeyPolicy CreateOpenGenericServiceKeyPolicy(LibraryFamily family) =>
        new OpenGenericServiceKeyPolicy(new DependencyInjectionNames(family));

    internal static ILibraryFamilyReader CreateLibraryFamilyReader() => new LibraryFamilyReader();

    internal static IRegistrationInvocationReader CreateRegistrationInvocationReader(LibraryFamily family)
    {
        var nameReader = new InvocationNameReader();
        var enclosingMethodReader = new EnclosingMethodReader();
        return new RegistrationInvocationReader(
            new DependencyInjectionNames(family),
            nameReader,
            new DependencyInjectionCallNamePolicy(),
            enclosingMethodReader,
            new GenericCallSiteReader(nameReader, enclosingMethodReader));
    }

    internal static IGeneratedCatalogRegistrationEmitter CreateCatalogRegistrationEmitter(LibraryFamily family) =>
        new GeneratedCatalogRegistrationEmitter(new DependencyInjectionNames(family));

    internal static IActivationClosureValidator CreateActivationClosureValidator() =>
        new ActivationClosureValidator();

    internal static IGeneratedApplicationMetadataReader CreateApplicationMetadataReader() =>
        new GeneratedApplicationMetadataReader();

    internal static IGeneratedApplicationMetadataEmitter CreateApplicationMetadataEmitter() =>
        new GeneratedApplicationMetadataEmitter();
}
