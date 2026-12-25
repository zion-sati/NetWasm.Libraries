// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.Extensions.DependencyInjection;
using NetWasm.Extensions.DependencyInjection.Generated;
using TUnit.Assertions;
using TUnit.Core;

namespace NetWasm.Extensions.Tests;

// The desktop build's container is used from many threads at once, with upstream's guarantees.
public sealed class ConcurrencyTests
{
    private const int Threads = 8;
    private const int Rounds = 200;
    private const int CatalogsPerThread = 50;

    [Test]
    public async Task ASingletonIsMadeOnce()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var made = 0;
            IServiceCollection services = new ServiceCollection();
            services.AddSingleton<Made>(_ =>
            {
                Interlocked.Increment(ref made);
                Thread.SpinWait(200);
                return new Made();
            });
            services.AddSingleton<MadeUser>();
            using var provider = services.BuildServiceProvider();

            var users = Together(_ => provider.GetRequiredService<MadeUser>());

            await Assert.That(users.Distinct().Count()).IsEqualTo(1);
            await Assert.That(made).IsEqualTo(1);
        }
    }

    [Test]
    public async Task AScopedServiceIsMadeOnceInItsScope()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var made = 0;
            IServiceCollection services = new ServiceCollection();
            services.AddScoped<Made>(_ =>
            {
                Interlocked.Increment(ref made);
                return new Made();
            });
            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();

            var values = Together(_ => scope.ServiceProvider.GetRequiredService<Made>());

            await Assert.That(values.Distinct().Count()).IsEqualTo(1);
            await Assert.That(made).IsEqualTo(1);
        }
    }

    [Test]
    public async Task EveryTransientDisposableIsDisposedOnce()
    {
        var disposed = new ConcurrentBag<DisposableService>();
        IServiceCollection services = new ServiceCollection();
        services.AddTransient<DisposableService>(_ => new DisposableService(disposed));
        var provider = services.BuildServiceProvider();

        var made = Together(_ => Enumerable.Range(0, Rounds).Select(_ => provider.GetRequiredService<DisposableService>()).ToArray())
            .SelectMany(values => values).ToArray();
        Together(_ =>
        {
            provider.Dispose();
            return 0;
        });

        await Assert.That(made.Distinct().Count()).IsEqualTo(Threads * Rounds);
        await Assert.That(disposed.Count).IsEqualTo(Threads * Rounds);
        await Assert.That(disposed.Distinct().Count()).IsEqualTo(Threads * Rounds);
    }

    [Test]
    public async Task AServiceFinishedAfterDisposalIsDisposedAndRefused()
    {
        var disposed = new ConcurrentBag<DisposableService>();
        using var entered = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        IServiceCollection services = new ServiceCollection();
        services.AddSingleton<DisposableService>(_ =>
        {
            entered.Set();
            resume.Wait();
            return new DisposableService(disposed);
        });
        var provider = services.BuildServiceProvider();

        var resolving = Task.Run(() => provider.GetRequiredService<DisposableService>());
        entered.Wait();
        provider.Dispose();
        resume.Set();

        Exception? failure = null;
        try
        {
            await resolving;
        }
        catch (ObjectDisposedException exception)
        {
            failure = exception;
        }

        await Assert.That(failure).IsNotNull();
        await Assert.That(disposed.Count).IsEqualTo(1);
    }

    [Test]
    public async Task AnAsyncOnlyServiceFinishedAfterDisposalIsDisposedAndRefused()
    {
        var disposals = 0;
        using var entered = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        IServiceCollection services = new ServiceCollection();
        services.AddSingleton<AsyncService>(_ =>
        {
            entered.Set();
            resume.Wait();
            return new AsyncService(() => Interlocked.Increment(ref disposals));
        });
        var provider = services.BuildServiceProvider();

        var resolving = Task.Run(() => provider.GetRequiredService<AsyncService>());
        entered.Wait();
        await provider.DisposeAsync();
        resume.Set();

        Exception? failure = null;
        try
        {
            await resolving;
        }
        catch (ObjectDisposedException exception)
        {
            failure = exception;
        }

        await Assert.That(failure).IsNotNull();
        await Assert.That(disposals).IsEqualTo(1);
    }

    // Each singleton has its own lock, so a factory can wait for another thread that resolves a different one.
    [Test]
    public async Task AFactoryCanWaitForAThreadThatResolvesAnotherSingleton()
    {
        IServiceCollection services = new ServiceCollection();
        services.AddSingleton<Made>(static _ => new Made());
        services.AddSingleton<MadeUser>(static provider =>
            new MadeUser(Task.Run(() => provider.GetRequiredService<Made>()).GetAwaiter().GetResult()));
        using var provider = services.BuildServiceProvider();

        var user = await Task.Run(() => provider.GetRequiredService<MadeUser>()).WaitAsync(TimeSpan.FromSeconds(60));

        await Assert.That(ReferenceEquals(user.Made, provider.GetRequiredService<Made>())).IsTrue();
    }

    // Assemblies register their catalogs as they load, which can be while other threads build containers from the others.
    [Test]
    public async Task CatalogsCanBeRegisteredWhileOtherThreadsBuildContainers()
    {
        var used = Together(index => Enumerable.Range(0, CatalogsPerThread).All(round =>
        {
            var made = new Cataloged();
            var activation = new GeneratedActivationDescriptor(
                $"catalog {index}.{round}", typeof(Cataloged), typeof(Cataloged), [], _ => made, [], false, []);
            GeneratedActivationRegistry.Register(new GeneratedActivationManifest([activation]));
            IServiceCollection services = new ServiceCollection();
            services.AddGeneratedSingleton(activation);
            services.AddSingleton<MadeUser>();
            services.AddSingleton<Made>(static _ => new Made());
            using var provider = services.BuildServiceProvider();
            return ReferenceEquals(provider.GetRequiredService<Cataloged>(), made) &&
                ReferenceEquals(provider.GetRequiredService<MadeUser>().Made, provider.GetRequiredService<Made>());
        }));

        await Assert.That(used.All(all => all)).IsTrue();
    }

    // Every thread enters its work at the same time.
    private static T[] Together<T>(Func<int, T> work)
    {
        using var barrier = new Barrier(Threads);
        var results = new T[Threads];
        var failures = new ConcurrentQueue<Exception>();
        var threads = Enumerable.Range(0, Threads).Select(index => new Thread(() =>
        {
            try
            {
                barrier.SignalAndWait();
                results[index] = work(index);
            }
            catch (Exception exception)
            {
                failures.Enqueue(exception);
            }
        })).ToArray();
        foreach (var thread in threads)
        {
            thread.Start();
        }

        foreach (var thread in threads)
        {
            thread.Join();
        }

        return failures.IsEmpty ? results : throw new AggregateException(failures);
    }
}

internal sealed class Made;

internal sealed class Cataloged;

internal sealed class MadeUser(Made made)
{
    internal Made Made { get; } = made;
}

internal sealed class DisposableService(ConcurrentBag<DisposableService> disposed) : IDisposable
{
    public void Dispose() => disposed.Add(this);
}

internal sealed class AsyncService(Action disposed) : IAsyncDisposable
{
    public ValueTask DisposeAsync()
    {
        disposed();
        return default;
    }
}
