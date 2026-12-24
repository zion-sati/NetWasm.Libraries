// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NetWasm.Microsoft.Extensions.DependencyInjection.RegisteringLibrary;
using TUnit.Assertions;
using TUnit.Core;

namespace NetWasm.Microsoft.Extensions.DependencyInjection.RegistrationShapes;

// Every way a large program composes itself: services registered in several assemblies, by type, by factory and by
// instance, replaced and removed. This file compiles twice on desktop, against Microsoft's container and against the
// mirror's, so one expectation holds for both.
public sealed class RegistrationShapeTests
{
    [Test]
    public async Task AServiceIsMadeOnceByItsImplementationType()
    {
        using var provider = Build(services => services
            .AddSingleton<IClock, Clock>()
            .AddSingleton<IConsumer, Consumer>());

        var consumer = provider.GetRequiredService<IConsumer>();

        await Assert.That(consumer.GetType()).IsEqualTo(typeof(Consumer));
        await Assert.That(ReferenceEquals(consumer, provider.GetRequiredService<IConsumer>())).IsTrue();
        await Assert.That(ReferenceEquals(consumer.Clock, provider.GetRequiredService<IClock>())).IsTrue();
    }

    [Test]
    public async Task AServiceRegisteredAsItselfIsMadeByItsOwnConstructor()
    {
        using var provider = Build(services => services.AddSingleton<Clock>().AddSingleton<IClock>(p => p.GetRequiredService<Clock>()));

        await Assert.That(ReferenceEquals(provider.GetRequiredService<Clock>(), provider.GetRequiredService<IClock>())).IsTrue();
        await Assert.That(provider.GetService<Consumer>() is null).IsTrue();
    }

    [Test]
    public async Task FactoriesRunOnceWithTheProvider()
    {
        var made = 0;
        using var provider = Build(services =>
        {
            services.AddSingleton<IClock>(static _ => new Clock());
            services.AddSingleton<IConsumer>(p =>
            {
                made++;
                return new Consumer(p.GetRequiredService<IClock>());
            });
            services.AddSingleton(p => new Report(p.GetRequiredService<IConsumer>()));
        });

        var report = provider.GetRequiredService<Report>();

        await Assert.That(ReferenceEquals(report.Consumer, provider.GetRequiredService<IConsumer>())).IsTrue();
        await Assert.That(made).IsEqualTo(1);
    }

    [Test]
    public async Task InstancesAreTheServiceUnderTheirStaticType()
    {
        IClock? absent = null;
        var report = new Report(new Consumer(new Clock()));
        using var provider = Build(services =>
        {
            services.AddSingleton(report);
            services.AddSingleton(absent as IClock ?? Clock.Default);
            services.AddSingleton<IConsumer>(report.Consumer);
        });

        await Assert.That(ReferenceEquals(provider.GetRequiredService<Report>(), report)).IsTrue();
        await Assert.That(ReferenceEquals(provider.GetRequiredService<IClock>(), Clock.Default)).IsTrue();
        await Assert.That(ReferenceEquals(provider.GetRequiredService<IConsumer>(), report.Consumer)).IsTrue();
        await Assert.That(provider.GetService<Clock>() is null).IsTrue();
    }

    [Test]
    public async Task ADelegateIsAService()
    {
        using var provider = Build(services => services
            .AddSingleton<Func<string, Named>>(static _ => static name => new Named(name))
            .AddSingleton<NamedFactoryUser>());

        await Assert.That(provider.GetRequiredService<NamedFactoryUser>().Make("a").Name).IsEqualTo("a");
    }

    [Test]
    public async Task TryAddKeepsTheFirstRegistration()
    {
        var first = new Named("first");
        using var provider = Build(services =>
        {
            services.TryAddSingleton<IClock, Clock>();
            services.TryAddSingleton<IClock, OtherClock>();
            services.TryAddSingleton(first);
            services.TryAddSingleton(new Named("second"));
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton<IConsumer>(static p => new Consumer(p.GetRequiredService<IClock>()));
            services.TryAddSingleton<IConsumer>(static _ => throw new InvalidOperationException("The second factory ran."));
            services.TryAddSingleton(p => new Report(p.GetRequiredService<IConsumer>()));
            services.TryAddSingleton<Seconds>();
        });

        await Assert.That(provider.GetRequiredService<IClock>().GetType()).IsEqualTo(typeof(Clock));
        await Assert.That(provider.GetServices<IClock>().Count()).IsEqualTo(1);
        await Assert.That(ReferenceEquals(provider.GetRequiredService<Named>(), first)).IsTrue();
        await Assert.That(ReferenceEquals(provider.GetRequiredService<TimeProvider>(), TimeProvider.System)).IsTrue();
        await Assert.That(ReferenceEquals(provider.GetRequiredService<Report>().Consumer, provider.GetRequiredService<IConsumer>())).IsTrue();
        await Assert.That(provider.GetRequiredService<Seconds>().Clock.GetType()).IsEqualTo(typeof(Clock));
    }

    [Test]
    public async Task ReplaceTakesEveryDescriptorForm()
    {
        var named = new Named("replacement");
        var consumer = new Consumer(new OtherClock());
        using var provider = Build(services =>
        {
            services.AddSingleton<IClock, Clock>();
            services.AddSingleton<IConsumer, Consumer>();
            services.AddSingleton(new Named("original"));
            services.AddSingleton<Report>();
            services.Replace(ServiceDescriptor.Singleton<IClock, OtherClock>());
            services.Replace(ServiceDescriptor.Singleton<IConsumer>(consumer));
            services.Replace(ServiceDescriptor.Singleton(named));
            services.Replace(ServiceDescriptor.Singleton<Report>(static p => new Report(p.GetRequiredService<IConsumer>())));
        });

        await Assert.That(provider.GetRequiredService<IClock>().GetType()).IsEqualTo(typeof(OtherClock));
        await Assert.That(provider.GetServices<IClock>().Count()).IsEqualTo(1);
        await Assert.That(ReferenceEquals(provider.GetRequiredService<IConsumer>(), consumer)).IsTrue();
        await Assert.That(ReferenceEquals(provider.GetRequiredService<Named>(), named)).IsTrue();
        await Assert.That(ReferenceEquals(provider.GetRequiredService<Report>().Consumer, consumer)).IsTrue();
    }

    [Test]
    public async Task RemoveAllClearsAServiceForItsReplacement()
    {
        using var provider = Build(services =>
        {
            services.AddSingleton<IStep, FirstStep>();
            services.AddSingleton<IStep, SecondStep>();
            services.AddSingleton<StepList>();
            services.RemoveAll<IStep>();
            services.AddSingleton<IStep>(new NamedStep("only"));
        });

        await Assert.That(provider.GetRequiredService<StepList>().Text).IsEqualTo("only");
        await Assert.That(provider.GetRequiredService<IStep>().Name).IsEqualTo("only");
    }

    [Test]
    public async Task EveryRegistrationOfAServiceArrivesInOrder()
    {
        using var provider = Build(services =>
        {
            services.AddSingleton<IStep, FirstStep>();
            services.AddSingleton<IStep>(new NamedStep("instance"));
            services.AddSingleton<IStep>(static _ => new NamedStep("factory"));
            services.AddSingleton<IStep, SecondStep>();
            services.AddSingleton<StepList>();
        });

        var steps = provider.GetServices<IStep>().ToArray();

        await Assert.That(provider.GetRequiredService<StepList>().Text).IsEqualTo("first,instance,factory,second");
        await Assert.That(ReferenceEquals(steps[3], provider.GetRequiredService<IStep>())).IsTrue();
        await Assert.That(ReferenceEquals(steps[0], provider.GetServices<IStep>().First())).IsTrue();
    }

    [Test]
    public async Task ASequenceOfAnUnregisteredServiceIsEmpty()
    {
        using var provider = Build(services => services.AddSingleton<StepList>());

        await Assert.That(provider.GetRequiredService<StepList>().Text).IsEqualTo("");
    }

    [Test]
    public async Task AGenericMethodRegistersTheTypeItIsCalledWith()
    {
        using var provider = Build(services =>
        {
            services.AddSingleton<IClock, Clock>();
            services.AddStep<ClockStep>();
            services.AddStep<FirstStep>();
            services.AddSingleton<StepList>();
        });

        await Assert.That(provider.GetRequiredService<StepList>().Text).IsEqualTo("clock,first");
        await Assert.That(ReferenceEquals(provider.GetRequiredService<FirstStep>(), provider.GetRequiredService<IStep>())).IsTrue();
    }

    [Test]
    public async Task AGenericMethodRegistersAFactoryThatResolvesItsType()
    {
        using var provider = Build(services =>
        {
            services.AddSingleton<FirstStep>();
            services.AddSingleton<SecondStep>();
            AddKeys<FirstStep>(services, 1, 2);
            AddKeys<SecondStep>(services, 3);
        });

        var registrations = provider.GetServices<StepRegistration>().ToArray();

        await Assert.That(string.Join(",", registrations.Select(registration => $"{registration.Key}{registration.Step.Name}")))
            .IsEqualTo("1first,2first,3second");
        await Assert.That(ReferenceEquals(registrations[0].Step, registrations[1].Step)).IsTrue();
    }

    [Test]
    public async Task ATransientServiceIsMadeForEachRequest()
    {
        using var provider = Build(services => services
            .AddTransient<Named>(static _ => new Named("factory"))
            .AddTransient<Clock>()
            .AddTransient<IClock>(p => p.GetRequiredService<Clock>()));

        await Assert.That(ReferenceEquals(provider.GetRequiredService<Clock>(), provider.GetRequiredService<Clock>())).IsFalse();
        await Assert.That(ReferenceEquals(provider.GetRequiredService<IClock>(), provider.GetRequiredService<IClock>())).IsFalse();
        await Assert.That(ReferenceEquals(provider.GetRequiredService<Named>(), provider.GetRequiredService<Named>())).IsFalse();
    }

    [Test]
    public async Task AnotherAssemblysInternalTypesResolve()
    {
        using var provider = Build(services =>
        {
            services.AddLibraryReport();
            services.AddSingleton<LibraryUser>();
        });

        await Assert.That(provider.GetRequiredService<LibraryUser>().Report.Text).IsEqualTo("first,second");
    }

    [Test]
    public async Task TheLargestSatisfiableConstructorIsUsed()
    {
        using var small = Build(services => services.AddSingleton<Choosing>().AddSingleton<IClock, Clock>());
        using var large = Build(services => services
            .AddSingleton<Choosing>().AddSingleton<IClock, Clock>().AddSingleton(new Named("n")));

        await Assert.That(small.GetRequiredService<Choosing>().Used).IsEqualTo("clock");
        await Assert.That(large.GetRequiredService<Choosing>().Used).IsEqualTo("clock and name");
    }

    [Test]
    public async Task AnOptionalParameterKeepsItsDefault()
    {
        using var provider = Build(services => services.AddSingleton<Optional>());

        await Assert.That(provider.GetRequiredService<Optional>().Count).IsEqualTo(7);
        await Assert.That(provider.GetRequiredService<Optional>().Clock is null).IsTrue();
    }

    [Test]
    public async Task DisposalRunsInReverseOrderAndLeavesInstancesAlone()
    {
        var log = new List<string>();
        var instance = new Disposed("instance", log);
        var provider = Build(services =>
        {
            services.AddSingleton(log);
            services.AddSingleton(instance);
            services.AddSingleton<DisposedFirst>();
            services.AddSingleton<DisposedLast>();
            services.AddSingleton<IDisposed>(_ => new Disposed("factory", log));
        });
        _ = provider.GetRequiredService<Disposed>();
        _ = provider.GetRequiredService<DisposedLast>();
        _ = provider.GetRequiredService<IDisposed>();

        provider.Dispose();
        provider.Dispose();

        await Assert.That(string.Join(",", log)).IsEqualTo("factory,last,first");
        await Assert.That(Capture(() => provider.GetService(typeof(Disposed))) is ObjectDisposedException).IsTrue();
    }

    [Test]
    public async Task ValidationNamesWhatIsMissing()
    {
        var failure = Capture(() => Build(services => services.AddSingleton<IConsumer, Consumer>()));

        var inner = (failure as AggregateException)?.InnerExceptions;
        await Assert.That(inner?.Count).IsEqualTo(1);
        await Assert.That(inner![0].InnerException?.Message)
            .IsEqualTo($"Unable to resolve service for type '{typeof(IClock)}' while attempting to activate '{typeof(Consumer)}'.");
    }

    [Test]
    public async Task ACircularDependencyFails()
    {
        IServiceCollection services = new ServiceCollection();
        services.AddSingleton<CircularA>();
        services.AddSingleton<CircularB>();
        using var provider = services.BuildServiceProvider();

        var failure = Capture(() => provider.GetRequiredService<CircularA>());

        await Assert.That(failure is InvalidOperationException).IsTrue();
        await Assert.That(failure!.Message.StartsWith(
            $"A circular dependency was detected for the service of type '{typeof(CircularA)}'.", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task AFactorysExceptionReachesTheCallerAndTheNextRequestRunsItAgain()
    {
        var runs = 0;
        using var provider = Build(services => services.AddSingleton<IClock>(_ =>
            ++runs == 1 ? throw new FormatException("not yet") : new Clock()));

        var failure = Capture(() => provider.GetRequiredService<IClock>());

        await Assert.That(failure is FormatException).IsTrue();
        await Assert.That(provider.GetRequiredService<IClock>().GetType()).IsEqualTo(typeof(Clock));
        await Assert.That(runs).IsEqualTo(2);
    }

    private static ServiceProvider Build(Action<IServiceCollection> register)
    {
        IServiceCollection services = new ServiceCollection();
        register(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    private static void AddKeys<TStep>(IServiceCollection services, params int[] keys)
        where TStep : class, IStep
    {
        foreach (var key in keys)
        {
            services.AddSingleton<StepRegistration>(provider =>
                new StepRegistration(key, provider.GetRequiredService<TStep>()));
        }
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

internal static class StepServiceCollectionExtensions
{
    internal static IServiceCollection AddStep<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(
        this IServiceCollection services)
        where T : class, IStep
    {
        services.AddSingleton<T>();
        services.AddSingleton<IStep>(provider => provider.GetRequiredService<T>());
        return services;
    }
}

internal interface IClock;

internal sealed class Clock : IClock
{
    internal static Clock Default { get; } = new();
}

internal sealed class OtherClock : IClock;

internal interface IConsumer
{
    IClock Clock { get; }
}

internal sealed class Consumer(IClock clock) : IConsumer
{
    public IClock Clock { get; } = clock;
}

internal sealed class Report(IConsumer consumer)
{
    internal IConsumer Consumer { get; } = consumer;
}

internal sealed class Seconds(IClock clock)
{
    internal IClock Clock { get; } = clock;
}

internal sealed class Named(string name)
{
    internal string Name { get; } = name;
}

internal sealed class NamedFactoryUser(Func<string, Named> create)
{
    internal Named Make(string name) => create(name);
}

internal interface IStep
{
    string Name { get; }
}

internal sealed class FirstStep : IStep
{
    public string Name => "first";
}

internal sealed class SecondStep : IStep
{
    public string Name => "second";
}

internal sealed class NamedStep(string name) : IStep
{
    public string Name { get; } = name;
}

internal sealed class ClockStep(IClock clock) : IStep
{
    public string Name => clock is Clock ? "clock" : "other";
}

internal sealed class StepList(IEnumerable<IStep> steps)
{
    internal string Text => string.Join(",", steps.Select(step => step.Name));
}

internal sealed record StepRegistration(int Key, IStep Step);

internal sealed class LibraryUser(ILibraryReport report)
{
    internal ILibraryReport Report { get; } = report;
}

internal sealed class Choosing
{
    public Choosing(IClock clock) => Used = "clock";

    public Choosing(IClock clock, Named name) => Used = "clock and name";

    internal string Used { get; }
}

internal sealed class Optional(IClock? clock = null, int count = 7)
{
    internal IClock? Clock { get; } = clock;

    internal int Count { get; } = count;
}

internal interface IDisposed;

internal sealed class Disposed(string name, List<string> log) : IDisposed, IDisposable
{
    public void Dispose() => log.Add(name);
}

internal sealed class DisposedFirst(List<string> log) : IDisposable
{
    public void Dispose() => log.Add("first");
}

internal sealed class DisposedLast(DisposedFirst first, List<string> log) : IDisposable
{
    internal DisposedFirst First { get; } = first;

    public void Dispose() => log.Add("last");
}

internal sealed class CircularA(CircularB b)
{
    internal CircularB B { get; } = b;
}

internal sealed class CircularB(CircularA a)
{
    internal CircularA A { get; } = a;
}
