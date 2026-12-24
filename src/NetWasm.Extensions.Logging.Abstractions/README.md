# NetWasm.Extensions.Logging.Abstractions

The logging contracts (`ILogger`, `ILogger<T>`, `ILoggerProvider`), the null
loggers and the `[LoggerMessage]` source generator for NetWasm and for .NET,
under the namespace `NetWasm.Extensions.Logging`.

`ILogger<T>` resolved from the container has its category name written at build
time. To make a logger by hand, use `ILoggerFactory.CreateLogger(string)`:
`new Logger<T>(factory)` and `factory.CreateLogger<T>()` read the name by
reflection and are rejected.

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
