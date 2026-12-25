# NetWasm.Extensions.DependencyInjection

A dependency-injection container for NetWasm (`net10.0-netwasm`) and for .NET
(`net10.0`), under the namespace `NetWasm.Extensions.DependencyInjection`. The
package's source generator writes the constructor calls at build time, so
resolving a service uses no reflection and no run-time code generation, and a
.NET program can publish with Native AOT.

```csharp
using NetWasm.Extensions.DependencyInjection;

IServiceCollection services = new ServiceCollection();
services.AddSingleton<IClock, Clock>();
services.AddSingleton<Report>();
using var provider = services.BuildServiceProvider();
var report = provider.GetRequiredService<Report>();
```

Every assembly that registers services by type must reference this package
directly or through another package, so that the generator runs in it. A type the
generator did not see registered fails to resolve, with a message that names it.

On .NET the container may be used from many threads at once, with the same
guarantees as Microsoft's: one instance of a singleton, and one of a scoped
service in each scope.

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
