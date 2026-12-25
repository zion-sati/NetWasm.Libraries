# NetWasm.Extensions.DependencyInjection.Abstractions

The dependency-injection contracts (`IServiceCollection`, `ServiceDescriptor`,
`ServiceLifetime`, the `GetRequiredService` extensions and the rest) for NetWasm
and for .NET, under the namespace `NetWasm.Extensions.DependencyInjection`.

## Which package to use

- `NetWasm.Extensions.*` has its own namespaces and assembly names. It never
  replaces Microsoft's libraries, so a program can use it on .NET and beside
  Microsoft's packages.
- `NetWasm.Microsoft.Extensions.*` has Microsoft's names and takes the place of
  Microsoft's libraries in a NetWasm application, so packages built against
  Microsoft's work with it. It targets NetWasm only.

Both are built from the same source. Their types are different types, so a
project uses one family: referencing the dependency-injection libraries of both
is a build error (NWDI023).
