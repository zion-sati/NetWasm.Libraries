// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TUnit.Assertions;
using TUnit.Core;

namespace NetWasm.Microsoft.Extensions.Logging.RegistrationShapes;

// Logging as a program with its own providers composes it. Like RegistrationShapeTests, this file compiles against
// Microsoft's packages and against the mirrors.
public sealed partial class LoggingShapeTests
{
    [Test]
    public async Task AProvidersOwnFilterDecidesWhatItReceives()
    {
        var log = new List<string>();
        IServiceCollection services = new ServiceCollection();
        services.AddLogging(logging => logging
            .AddProvider(new ListLoggerProvider(log))
            .AddFilter<ListLoggerProvider>(static level => level >= LogLevel.Warning)
            .SetMinimumLevel(LogLevel.Trace));
        services.AddSingleton<LoggingUser>();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        provider.GetRequiredService<LoggingUser>().Work();

        await Assert.That(string.Join(";", log)).IsEqualTo($"{typeof(LoggingUser)}|Warning|4101|half done: 2");
    }

    [Test]
    public async Task AProviderRegisteredByTypeReceivesEveryLevel()
    {
        IServiceCollection services = new ServiceCollection();
        services.AddSingleton(new List<string>());
        services.AddLogging(static logging => logging.SetMinimumLevel(LogLevel.Trace));
        services.AddSingleton<ILoggerProvider, ListLoggerProvider>();
        services.AddSingleton<LoggingUser>();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        provider.GetRequiredService<LoggingUser>().Work();

        var category = typeof(LoggingUser).ToString();
        await Assert.That(string.Join(";", provider.GetRequiredService<List<string>>()))
            .IsEqualTo($"{category}|Trace|4100|started step;{category}|Warning|4101|half done: 2");
    }

    [Test]
    public async Task ALoggerRegisteredFirstIsKept()
    {
        IServiceCollection services = new ServiceCollection();
        services.TryAddSingleton<ILogger>(NullLogger.Instance);
        services.AddLogging();
        using var provider = services.BuildServiceProvider();

        await Assert.That(ReferenceEquals(provider.GetRequiredService<ILogger>(), NullLogger.Instance)).IsTrue();
        await Assert.That(provider.GetRequiredService<ILogger<LoggingShapeTests>>().IsEnabled(LogLevel.Critical)).IsFalse();
        await Assert.That(provider.GetRequiredService<ILoggerFactory>().CreateLogger("x").IsEnabled(LogLevel.Critical)).IsFalse();
    }

    [Test]
    public async Task ScopesReachAProvidersLogger()
    {
        var log = new List<string>();
        using var factory = LoggerFactory.Create(logging => logging.AddProvider(new ListLoggerProvider(log)));
        var logger = factory.CreateLogger("category");

        using (logger.BeginScope("scope"))
        {
            logger.LogInformation("inside");
        }

        await Assert.That(string.Join(";", log)).IsEqualTo("begin scope;category|Information|0|inside;end scope");
    }
}

internal sealed partial class LoggingUser(ILogger<LoggingUser> logger)
{
    internal void Work()
    {
        LogStarted(logger, "step");
        LogHalfDone(logger, 2);
    }

    [LoggerMessage(EventId = 4100, Level = LogLevel.Trace, Message = "started {Name}")]
    private static partial void LogStarted(ILogger logger, string name);

    [LoggerMessage(EventId = 4101, Level = LogLevel.Warning, Message = "half done: {Count}")]
    private static partial void LogHalfDone(ILogger logger, int count);
}

internal sealed class ListLoggerProvider(List<string> log) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new ListLogger(categoryName, log);

    public void Dispose()
    {
    }
}

internal sealed class ListLogger(string category, List<string> log) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull
    {
        log.Add($"begin {state}");
        return new Scope(state.ToString()!, log);
    }

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        log.Add($"{category}|{logLevel}|{eventId.Id}|{formatter(state, exception)}");

    private sealed class Scope(string name, List<string> log) : IDisposable
    {
        public void Dispose() => log.Add($"end {name}");
    }
}
