// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Threading.Tasks;
using NetWasm.Extensions.DependencyInjection;
using NetWasm.Extensions.Logging;
using NetWasm.Extensions.Logging.Abstractions;
using NetWasm.Extensions.Options;
using TUnit.Assertions;
using TUnit.Core;

namespace NetWasm.Extensions.Tests;

public sealed class MirrorNameTests
{
    [Test]
    public async Task EachLibraryHasItsOwnName()
    {
        await Assert.That(typeof(ServiceProvider).FullName).IsEqualTo("NetWasm.Extensions.DependencyInjection.ServiceProvider");
        await Assert.That(typeof(IServiceCollection).FullName).IsEqualTo("NetWasm.Extensions.DependencyInjection.IServiceCollection");
        await Assert.That(typeof(LoggerFactory).FullName).IsEqualTo("NetWasm.Extensions.Logging.LoggerFactory");
        await Assert.That(typeof(NullLogger).FullName).IsEqualTo("NetWasm.Extensions.Logging.Abstractions.NullLogger");
        await Assert.That(typeof(OptionsMonitor<object>).Namespace).IsEqualTo("NetWasm.Extensions.Options");
    }
}
