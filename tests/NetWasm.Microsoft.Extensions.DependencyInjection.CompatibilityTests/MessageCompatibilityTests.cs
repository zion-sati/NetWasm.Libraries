// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using Microsoft.Extensions.DependencyInjection;

using System;
using System.Threading.Tasks;
using TUnit.Assertions;
using TUnit.Core;

namespace NetWasm.Microsoft.Extensions.DependencyInjection.CompatibilityTests;

// The container's failures carry upstream's messages, naming the services involved. This file compiles into both
// lanes: on net10.0 it runs against Microsoft's container, which fixes the expected text, and on net10.0-netwasm
// against the port, through the same registration calls.
public sealed class MessageCompatibilityTests
{
    private static readonly string Scoped = "scoped";

    [Test]
    public async Task ResolvingAScopedServiceFromTheRootNamesIt()
    {
        var services = new ServiceCollection();
        services.AddScoped<IMessageWorker, MessageWorker>();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        var failure = Capture(() => provider.GetRequiredService<IMessageWorker>());

        await Assert.That(failure?.Message)
            .IsEqualTo($"Cannot resolve {Scoped} service '{typeof(IMessageWorker)}' from root provider.");
    }

    [Test]
    public async Task ResolvingFromTheRootAServiceThatNeedsAScopedOneNamesBoth()
    {
        var services = new ServiceCollection();
        services.AddScoped<IMessageWorker, MessageWorker>();
        services.AddTransient<IMessageReport, MessageReport>();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        var failure = Capture(() => provider.GetRequiredService<IMessageReport>());

        await Assert.That(failure?.Message).IsEqualTo(
            $"Cannot resolve '{typeof(IMessageReport)}' from root provider because it requires {Scoped} service '{typeof(IMessageWorker)}'.");
    }

    [Test]
    public async Task ASingletonConsumingAScopedServiceNamesBoth()
    {
        var services = new ServiceCollection();
        services.AddScoped<IMessageWorker, MessageWorker>();
        services.AddSingleton<IMessageReport, MessageReport>();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        var failure = Capture(() => scope.ServiceProvider.GetRequiredService<IMessageReport>());

        await Assert.That(failure?.Message).IsEqualTo(
            $"Cannot consume {Scoped} service '{typeof(IMessageWorker)}' from singleton '{typeof(IMessageReport)}'.");
    }

    [Test]
    public async Task AnUnregisteredServiceNamesItsType()
    {
        using var provider = new ServiceCollection().BuildServiceProvider();

        var failure = Capture(() => provider.GetRequiredService<IMessageMissing>());

        await Assert.That(failure?.Message).IsEqualTo($"No service for type '{typeof(IMessageMissing)}' has been registered.");
    }

    [Test]
    public async Task AnUnregisteredKeyedServiceNamesItsTypeAndKeyType()
    {
        using var provider = new ServiceCollection().BuildServiceProvider();

        var failure = Capture(() => provider.GetRequiredKeyedService<IMessageMissing>("blue"));

        await Assert.That(failure?.Message)
            .IsEqualTo($"No keyed service for type '{typeof(IMessageMissing)}' using key type '{typeof(string)}' has been registered.");
    }

    [Test]
    public async Task AnUnresolvableParameterOfTheOnlyConstructorNamesItAndTheType()
    {
        var services = new ServiceCollection();
        services.AddTransient<IMessageNeedy, MessageNeedy>();
        using var provider = services.BuildServiceProvider();

        var failure = Capture(() => provider.GetRequiredService<IMessageNeedy>());

        await Assert.That(failure?.Message).IsEqualTo(
            $"Unable to resolve service for type '{typeof(IMessageMissing)}' while attempting to activate '{typeof(MessageNeedy)}'.");
    }

    [Test]
    public async Task NoResolvableConstructorAmongSeveralNamesTheType()
    {
        var services = new ServiceCollection();
        services.AddTransient<IMessageTwoWays, MessageTwoWays>();
        using var provider = services.BuildServiceProvider();

        var failure = Capture(() => provider.GetRequiredService<IMessageTwoWays>());

        await Assert.That(failure?.Message).IsEqualTo(
            $"No constructor for type '{typeof(MessageTwoWays)}' can be instantiated using services from the service container and default values.");
    }

    [Test]
    public async Task AmbiguousConstructorsAreListedAsUpstreamFormatsThem()
    {
        // Two resolvable constructors of one length whose parameter types differ. Each is shown as reflection prints a
        // constructor: a primitive or nested parameter type by its name, any other by its full name.
        var services = new ServiceCollection();
        services.AddSingleton<IMessageWorker, MessageWorker>();
        services.AddSingleton<MessageAmbiguity.Inner>();
        services.AddTransient<MessageAmbiguity>();
        using var provider = services.BuildServiceProvider();

        var failure = Capture(() => provider.GetRequiredService<MessageAmbiguity>());

        await Assert.That(failure?.Message).IsEqualTo(string.Join(
            Environment.NewLine,
            $"Unable to activate type '{typeof(MessageAmbiguity)}'. The following constructors are ambiguous:",
            $"Void .ctor({typeof(IMessageWorker)}, Int32)",
            $"Void .ctor(Inner, {typeof(System.Collections.Generic.IEnumerable<IMessageWorker>)})"));
    }

    [Test]
    public async Task ACircularDependencyPrintsItsResolutionPath()
    {
        var services = new ServiceCollection();
        services.AddTransient<IMessageEgg, MessageEgg>();
        services.AddTransient<IMessageHen, MessageHen>();
        using var provider = services.BuildServiceProvider();

        var failure = Capture(() => provider.GetRequiredService<IMessageEgg>());

        await Assert.That(failure?.Message).IsEqualTo(
            $"A circular dependency was detected for the service of type '{typeof(IMessageEgg)}'.{Environment.NewLine}" +
            $"{typeof(IMessageEgg)}({typeof(MessageEgg)}) -> {typeof(IMessageHen)}({typeof(MessageHen)}) -> {typeof(IMessageEgg)}");
    }

    [Test]
    public async Task BuildValidationWrapsEachFailureWithItsDescriptor()
    {
        var services = new ServiceCollection();
        services.AddTransient<IMessageNeedy, MessageNeedy>();

        var failure = Capture(() => services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true }));

        await Assert.That(failure is AggregateException).IsTrue();
        var aggregate = (AggregateException)failure!;
        await Assert.That(aggregate.Message.StartsWith("Some services are not able to be constructed (", StringComparison.Ordinal)).IsTrue();
        await Assert.That(aggregate.InnerExceptions.Count).IsEqualTo(1);
        var inner = aggregate.InnerExceptions[0];
        var cause = $"Unable to resolve service for type '{typeof(IMessageMissing)}' while attempting to activate '{typeof(MessageNeedy)}'.";
        await Assert.That(inner.InnerException?.Message).IsEqualTo(cause);
        await Assert.That(inner.Message.StartsWith("Error while validating the service descriptor '", StringComparison.Ordinal)).IsTrue();
        await Assert.That(inner.Message.EndsWith("': " + cause, StringComparison.Ordinal)).IsTrue();
    }

    private static Exception? Capture(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }
}

internal interface IMessageWorker;

internal sealed class MessageWorker : IMessageWorker;

internal interface IMessageReport;

internal sealed class MessageReport(IMessageWorker worker) : IMessageReport
{
    public IMessageWorker Worker { get; } = worker;
}

internal interface IMessageMissing;

internal interface IMessageNeedy;

internal sealed class MessageNeedy(IMessageMissing missing) : IMessageNeedy
{
    public IMessageMissing Missing { get; } = missing;
}

internal interface IMessageTwoWays;

internal sealed class MessageTwoWays : IMessageTwoWays
{
    public MessageTwoWays(IMessageMissing missing) => _ = missing;

    public MessageTwoWays(IMessageMissing missing, IMessageWorker worker) => _ = (missing, worker);
}

internal sealed class MessageAmbiguity
{
    public MessageAmbiguity(IMessageWorker worker, int count = 1) => _ = (worker, count);

    public MessageAmbiguity(Inner inner, System.Collections.Generic.IEnumerable<IMessageWorker> workers) => _ = (inner, workers);

    internal sealed class Inner;
}

internal interface IMessageEgg;

internal sealed class MessageEgg(IMessageHen hen) : IMessageEgg
{
    public IMessageHen Hen { get; } = hen;
}

internal interface IMessageHen;

internal sealed class MessageHen(IMessageEgg egg) : IMessageHen
{
    public IMessageEgg Egg { get; } = egg;
}
