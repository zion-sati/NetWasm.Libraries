// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using Microsoft.Extensions.DependencyInjection;

namespace NetWasm.Microsoft.Extensions.DependencyInjection.StockCompiledLibrary;

// A generic resolution compiled into a library, as SwitchMediator's service provider adapter is: the application's
// registration generator never sees the type it is called with.
public static class StockServiceResolver
{
    public static T Resolve<T>(IServiceProvider provider) where T : notnull => provider.GetRequiredService<T>();
}
