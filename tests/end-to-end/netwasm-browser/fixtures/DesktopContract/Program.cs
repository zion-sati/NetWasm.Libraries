// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Reflection;
using NetWasm.Browser;
using NetWasm.Browser.Testing;

// The netstandard2.1 build carries the contract only: a test project fakes it (NetWasm.Browser.Testing).
IBrowserEnvironment environment = new FakeBrowserEnvironment { Realm = JavaScriptRealm.Worker };
AssemblyName name = typeof(IBrowserEnvironment).Assembly.GetName();
byte[]? token = name.GetPublicKeyToken();
Console.WriteLine($"{name.Name} {name.Version} public key token: {(token is { Length: > 0 } ? Convert.ToHexString(token) : "none")}");
if (environment.Realm != JavaScriptRealm.Worker)
{
    Console.WriteLine("FAIL: the fake did not answer.");
    return 1;
}
if (typeof(IBrowserEnvironment).Assembly.GetType("NetWasm.Browser.BrowserEnvironment") is not null)
{
    Console.WriteLine("FAIL: the netstandard2.1 build contains the browser implementation.");
    return 2;
}
var jsonFailures = new System.Collections.Generic.List<string>();
ContractModels.ModelChecks.Run((ok, what) => { if (!ok) jsonFailures.Add(what); });
if (jsonFailures.Count > 0)
{
    Console.WriteLine("FAIL: browser JSON on .NET: " + string.Join("; ", jsonFailures));
    return 3;
}
var fetch = new FakeFetchClient().Map("GET", "/note", _ => FakeFetchClient.Json("{\"title\":\"from a fake\"}"));
var fetched = await fetch.GetFromJsonAsync("/note", ContractModels.ModelJson.Default.Note);
if (fetched?.Title != "from a fake")
{
    Console.WriteLine("FAIL: browser JSON through a fake fetch client.");
    return 4;
}
Console.WriteLine("ok: the contract is usable from net10.0 and holds no browser implementation; the fakes and browser JSON work on .NET");
return 0;
