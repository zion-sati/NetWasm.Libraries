# NetWasm.Microsoft.Extensions.DependencyInjection changelog

## Unreleased

- The source generator takes seconds instead of minutes in a large project: 3 seconds instead of 352 in one it writes
  132 files for. It asked the compiler what every call in the project means, and now asks only about calls whose name
  can register, request or activate a service, and about calls of generic methods that do so for their type arguments.

## 0.18.0

- A singleton first resolved inside a scope is created in the root scope, as in Microsoft's container. It used to be
  created in the scope that asked for it, so when that scope ended, the container disposed the singleton's transient
  dependencies, and the `IServiceProvider` it had been given stopped working, while the singleton was still in use.
  Those dependencies are now disposed with the root provider.
- Start-up work grows with the number of generated activations alone. Each activation was compared with every earlier
  one, and every assembly's were registered again for each assembly that followed.
