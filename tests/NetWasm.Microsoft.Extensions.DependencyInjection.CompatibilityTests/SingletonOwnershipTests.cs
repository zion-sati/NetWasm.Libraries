// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using TUnit.Assertions;
using TUnit.Core;

namespace NetWasm.Microsoft.Extensions.DependencyInjection.SingletonOwnership;

// A singleton outlives the scope that first asks for it, so everything made for it belongs to the root scope. This file
// runs against Microsoft's container on desktop and against the port on NetWasm, with one expectation for both.
public sealed class SingletonOwnershipTests
{
    [Test]
    public Task ADirectTransientDependencyLivesAsLongAsTheSingleton() => VerifyOwnedByRoot(
        services => services.AddTransient<Part>().AddSingleton<Owner>(),
        provider => provider.GetRequiredService<Owner>(),
        "owner", "part");

    [Test]
    public Task ANestedTransientDependencyLivesAsLongAsTheSingleton() => VerifyOwnedByRoot(
        services => services.AddTransient<Part>().AddTransient<Middle>().AddSingleton<Outer>(),
        provider => provider.GetRequiredService<Outer>(),
        "outer", "middle", "part");

    [Test]
    public Task AnAsyncDisposableDependencyLivesAsLongAsTheSingleton() => VerifyOwnedByRoot(
        services => services.AddTransient<AsyncPart>().AddTransient<EitherPart>().AddSingleton<AsyncOwner>(),
        provider => provider.GetRequiredService<AsyncOwner>(),
        "async owner", "either part async", "async part");

    [Test]
    public Task ADependencyASingletonFactoryAsksForLivesAsLongAsTheSingleton() => VerifyOwnedByRoot(
        services => services
            .AddTransient(provider => new Part(provider.GetRequiredService<List<string>>()))
            .AddSingleton(provider => new Owner(
                provider.GetRequiredService<Part>(), provider.GetRequiredService<List<string>>())),
        provider => provider.GetRequiredService<Owner>(),
        "owner", "part");

    [Test]
    public Task AKeyedDependencyLivesAsLongAsTheKeyedSingleton() => VerifyOwnedByRoot(
        services => services.AddKeyedTransient<Part>("key").AddKeyedSingleton<KeyedOwner>("key"),
        provider => provider.GetRequiredKeyedService<KeyedOwner>("key"),
        "keyed owner", "part");

    [Test]
    public Task EveryServiceOfASequenceDependencyLivesAsLongAsTheSingleton() => VerifyOwnedByRoot(
        services => services
            .AddTransient<IPart, Part>()
            .AddTransient<IPart, OtherPart>()
            .AddSingleton<SequenceOwner>(),
        provider => provider.GetRequiredService<SequenceOwner>(),
        "sequence owner", "other part", "part");

    [Test]
    public Task ASingletonFirstMadeForASequenceOwnsItsDependency() => VerifyOwnedByRoot(
        services => services.AddTransient<Part>().AddSingleton<IOwner, Owner>().AddSingleton<IOwner, SecondOwner>(),
        provider => provider.GetRequiredService<IEnumerable<IOwner>>().ToArray(),
        "second owner", "part", "owner", "part");

    [Test]
    [Arguments(Origin.Root)]
    [Arguments(Origin.Scope)]
    [Arguments(Origin.NestedScope)]
    public async Task TheProviderASingletonReceivesOutlivesTheScope(Origin origin)
    {
        var log = new List<string>();
        await using var provider = Build(log, services => services
            .AddTransient<Part>()
            .AddSingleton<ProviderUser>()
            .AddSingleton<IOwner>(received => new FactoryProviderUser(received)));

        var injected = await Resolve(provider, origin, scope => scope.GetRequiredService<ProviderUser>());
        var passed = (FactoryProviderUser)await Resolve(provider, origin, scope => scope.GetRequiredService<IOwner>());

        await Assert.That(injected.Provider.GetRequiredService<Part>() is not null).IsTrue();
        await Assert.That(passed.Provider.GetRequiredService<Part>() is not null).IsTrue();
        await Assert.That(ReferenceEquals(injected.Provider, passed.Provider)).IsTrue();
        await Assert.That(log.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments(Origin.Scope)]
    [Arguments(Origin.NestedScope)]
    public async Task AScopedServiceASingletonHoldsIsTheRootScopes(Origin origin)
    {
        var log = new List<string>();
        await using var provider = Build(log, services => services.AddScoped<Part>().AddSingleton<Owner>());

        var owner = await Resolve(provider, origin, scope => scope.GetRequiredService<Owner>());

        await Assert.That(log.Count).IsEqualTo(0);
        await Assert.That(ReferenceEquals(owner.Part, provider.GetRequiredService<Part>())).IsTrue();
    }

    [Test]
    [Arguments(Origin.Scope)]
    [Arguments(Origin.NestedScope)]
    public async Task TransientsOutsideASingletonStillEndWithTheirScope(Origin origin)
    {
        var log = new List<string>();
        await using var provider = Build(log, services => services.AddTransient<Part>().AddScoped<Middle>());

        _ = await Resolve(provider, origin, scope => (scope.GetRequiredService<Part>(), scope.GetRequiredService<Middle>()));

        await Assert.That(string.Join(", ", log)).IsEqualTo("middle, part, part");
    }

    private static async Task VerifyOwnedByRoot(
        Action<IServiceCollection> register,
        Func<IServiceProvider, object> resolve,
        params string[] disposed)
    {
        foreach (var origin in new[] { Origin.Root, Origin.Scope, Origin.NestedScope })
        {
            var log = new List<string>();
            var provider = Build(log, register);

            _ = await Resolve(provider, origin, resolve);
            await Assert.That($"{origin}: {string.Join(", ", log)}").IsEqualTo($"{origin}: ");

            await provider.DisposeAsync();
            await Assert.That($"{origin}: {string.Join(", ", log)}").IsEqualTo($"{origin}: {string.Join(", ", disposed)}");
        }
    }

    private static ServiceProvider Build(List<string> log, Action<IServiceCollection> register)
    {
        IServiceCollection services = new ServiceCollection();
        services.AddSingleton(log);
        register(services);
        return services.BuildServiceProvider();
    }

    // Resolves from the asked-for scope and then ends every scope.
    private static async Task<T> Resolve<T>(IServiceProvider provider, Origin origin, Func<IServiceProvider, T> resolve)
    {
        if (origin == Origin.Root)
        {
            return resolve(provider);
        }

        await using var scope = provider.CreateAsyncScope();
        return await Resolve(
            scope.ServiceProvider, origin == Origin.NestedScope ? Origin.Scope : Origin.Root, resolve);
    }
}

public enum Origin
{
    Root,
    Scope,
    NestedScope,
}

internal interface IPart;

internal sealed class Part(List<string> log) : IPart, IDisposable
{
    public void Dispose() => log.Add("part");
}

internal sealed class OtherPart(List<string> log) : IPart, IDisposable
{
    public void Dispose() => log.Add("other part");
}

internal sealed class AsyncPart(List<string> log) : IAsyncDisposable
{
    public async ValueTask DisposeAsync()
    {
        await Task.Yield();
        log.Add("async part");
    }
}

internal sealed class EitherPart(List<string> log) : IDisposable, IAsyncDisposable
{
    public void Dispose() => log.Add("either part");

    public ValueTask DisposeAsync()
    {
        log.Add("either part async");
        return default;
    }
}

internal sealed class Middle(Part part, List<string> log) : IDisposable
{
    internal Part Part { get; } = part;

    public void Dispose() => log.Add("middle");
}

internal sealed class Outer(Middle middle, List<string> log) : IDisposable
{
    internal Middle Middle { get; } = middle;

    public void Dispose() => log.Add("outer");
}

internal interface IOwner;

internal sealed class Owner(Part part, List<string> log) : IOwner, IDisposable
{
    internal Part Part { get; } = part;

    public void Dispose() => log.Add("owner");
}

internal sealed class SecondOwner(Part part, List<string> log) : IOwner, IDisposable
{
    internal Part Part { get; } = part;

    public void Dispose() => log.Add("second owner");
}

internal sealed class AsyncOwner(AsyncPart part, EitherPart either, List<string> log) : IAsyncDisposable
{
    internal AsyncPart Part { get; } = part;

    internal EitherPart Either { get; } = either;

    public ValueTask DisposeAsync()
    {
        log.Add("async owner");
        return default;
    }
}

internal sealed class KeyedOwner([FromKeyedServices("key")] Part part, List<string> log) : IDisposable
{
    internal Part Part { get; } = part;

    public void Dispose() => log.Add("keyed owner");
}

internal sealed class SequenceOwner(IEnumerable<IPart> parts, List<string> log) : IDisposable
{
    internal IPart[] Parts { get; } = parts.ToArray();

    public void Dispose() => log.Add("sequence owner");
}

internal sealed class ProviderUser(IServiceProvider provider)
{
    internal IServiceProvider Provider { get; } = provider;
}

internal sealed class FactoryProviderUser(IServiceProvider provider) : IOwner
{
    internal IServiceProvider Provider { get; } = provider;
}
