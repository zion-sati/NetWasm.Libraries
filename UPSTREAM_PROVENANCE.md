# Upstream provenance

Unless listed otherwise, the library sources are adapted from
<https://github.com/dotnet/dotnet> (the `src/runtime` subtree) at commit
`811225a482702af7ecc35d817966bc70b88a3a23`, under the MIT License.

| NetWasm package | Upstream source area | Adaptation boundary |
| --- | --- | --- |

The dependency-injection packages are adapted from
<https://github.com/dotnet/dotnet> commit
`b0f34d51fccc69fd334253924abd8d6853fad7aa`, from
`src/runtime/src/libraries/Microsoft.Extensions.DependencyInjection*`, under
the MIT License. Runtime constructor discovery and delegate creation are
replaced by deterministic source generation. The generator under `tools/` is
NetWasm-authored MIT-licensed code and is shipped only as a build-time analyzer.

The Configuration.Binder package and its generator under `tools/` are
NetWasm-authored MIT-licensed code. They reproduce the behavior of upstream's
reflection binder in `Microsoft.Extensions.Configuration.Binder` 11.0.0
(`src/runtime/src/libraries/Microsoft.Extensions.Configuration.Binder`); only
its exception messages and its source generator's list of types binding
cannot hold are taken from upstream's sources.

The Options and Logging packages, including the `LoggerMessage` source
generator, are adapted from the public .NET 10 release tag `v10.0.0`
(`b0f34d51fccc69fd334253924abd8d6853fad7aa`) under the MIT License. The
runtime profile replaces reflection-based provider discovery with explicit
managed provider identity, keeps console output synchronous, and excludes the
EventLog, EventSource, Debug, configuration-reload, background-queue, and
Generic Host surfaces.

`ServiceProviderKeyedServiceExtensions` retains the port's keyed lookup behavior
under the upstream declaring-type identity. The six non-extension forwarding
methods on `ServiceProviderServiceExtensions` are a NetWasm compatibility shim
for its 0.4.1 API; they are not additional upstream extension methods.

The `NetWasm.Extensions.*` packages (`src/NetWasm.Extensions.*`) hold no source of
their own: they compile the ports' files with the namespaces
`Microsoft.Extensions.{DependencyInjection,Internal,Logging,Options}` renamed to
`NetWasm.Extensions.*`, so everything above applies to them. Their .NET build
compiles the container's `ThreadSafe` files in place of `SingleThread`; those
follow upstream's locking in `CallSiteRuntimeResolver` and
`ServiceProviderEngineScope`. They are not strong-named, because they stand in
for no upstream assembly.

## NetWasm-authored packages

`NetWasm.Browser` (`src/NetWasm.Browser`) and its test fakes,
`NetWasm.Browser.Testing` (`src/NetWasm.Browser.Testing`), and the browser JSON generator
(`tools/NetWasm.Browser.Json.Generator`, shipped inside `NetWasm.Browser`), are NetWasm-authored
MIT-licensed code. They are not adapted from upstream and carry no upstream source. They are
not strong-named, because they stand in for no upstream assembly.
