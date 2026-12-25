// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using NetWasm.Extensions.Generators;

namespace NetWasm.Microsoft.Extensions.DependencyInjection.Generator;

/// <summary>The names of the types registrations, requests and generated code use, in one library family.</summary>
internal sealed class DependencyInjectionNames
{
    internal DependencyInjectionNames(LibraryFamily family)
    {
        Guard.NotNull(family, nameof(family));
        Namespace = family.RootNamespace + ".DependencyInjection";
        LoggerCategoryNameAttribute = family.RootNamespace + ".Logging.LoggerCategoryNameAttribute";
        ActivatorUtilities = Namespace + ".ActivatorUtilities";
        ServiceCollection = Namespace + ".IServiceCollection";
        ServiceCollectionExtensions = Namespace + ".ServiceCollectionServiceExtensions";
        ServiceCollectionDescriptorExtensions = Namespace + ".Extensions.ServiceCollectionDescriptorExtensions";
        ServiceDescriptor = Namespace + ".ServiceDescriptor";
        ServiceLifetime = Namespace + ".ServiceLifetime";
        ServiceProviderExtensions = Namespace + ".ServiceProviderServiceExtensions";
        ServiceProviderKeyedExtensions = Namespace + ".ServiceProviderKeyedServiceExtensions";
        KeyedServiceProvider = Namespace + ".IKeyedServiceProvider";
        KeyedService = Namespace + ".KeyedService";
        HttpClientFactoryServiceCollectionExtensions = Namespace + ".HttpClientFactoryServiceCollectionExtensions";
        HttpClientBuilderExtensions = Namespace + ".HttpClientBuilderExtensions";
        AnyKeyExpression = "global::" + KeyedService + ".AnyKey";
        ActivationRegistryExpression = "global::" + Namespace + ".Generated.GeneratedActivationRegistry";
    }

    internal string Namespace { get; }

    internal string LoggerCategoryNameAttribute { get; }

    internal string ActivatorUtilities { get; }

    internal string ServiceCollection { get; }

    internal string ServiceCollectionExtensions { get; }

    internal string ServiceCollectionDescriptorExtensions { get; }

    internal string ServiceDescriptor { get; }

    internal string ServiceLifetime { get; }

    internal string ServiceProviderExtensions { get; }

    internal string ServiceProviderKeyedExtensions { get; }

    internal string KeyedServiceProvider { get; }

    internal string KeyedService { get; }

    internal string HttpClientFactoryServiceCollectionExtensions { get; }

    internal string HttpClientBuilderExtensions { get; }

    internal string AnyKeyExpression { get; }

    internal string ActivationRegistryExpression { get; }
}
