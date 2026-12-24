// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Microsoft.Extensions.DependencyInjection;

namespace NetWasm.Microsoft.Extensions.DependencyInjection.RegisteringLibrary;

public interface ILibraryReport
{
    string Text { get; }
}

public interface ILibraryPart
{
    string Name { get; }
}

public static class LibraryServiceCollectionExtensions
{
    public static IServiceCollection AddLibraryReport(this IServiceCollection services)
    {
        services.AddSingleton<ILibraryPart, FirstPart>();
        services.AddSingleton<ILibraryPart, SecondPart>();
        services.AddSingleton<ILibraryReport, LibraryReport>();
        return services;
    }
}

internal sealed class FirstPart : ILibraryPart
{
    public string Name => "first";
}

internal sealed class SecondPart : ILibraryPart
{
    public string Name => "second";
}

internal sealed class LibraryReport(IEnumerable<ILibraryPart> parts) : ILibraryReport
{
    public string Text
    {
        get
        {
            var names = new List<string>();
            foreach (var part in parts)
            {
                names.Add(part.Name);
            }

            return string.Join(",", names);
        }
    }
}
