# NetWasm.Microsoft.Extensions.Configuration.Binder

Closed-world generated configuration binding for NetWasm (`net10.0-netwasm`). The bundled
generator discovers closed `ConfigurationBinder.Get<T>`, `Bind<T>`, and options
configuration calls (`Configure<T>`, `OptionsBuilder<T>.Bind` and `BindConfiguration`),
and the non-generic `Get(Type)`, `Bind(object)` and `GetValue(Type)` where the type is a
`typeof` or the instance's static type, and emits the binding upstream's reflection binder
performs on every type they reach:

- values a `TypeConverter` converts: numbers (also hexadecimal integers), `bool`, `char`,
  enums by name, number or flag list, `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`,
  `TimeSpan`, `Guid`, `Uri`, `Version`, `Half`, `Int128`, `UInt128`, `CultureInfo`, base64
  `byte[]` and types a `[TypeConverter]` names;
- classes, structs, records and interfaces, through a constructor's parameters or their
  properties, with get-only collection properties bound in place. An instance binds the
  properties of its run-time type: the generator tests it against the classes and structs
  the program declares, or references outside Microsoft's libraries, that derive from the
  bound type, and an object property tests it against every type the program binds;
- arrays, lists, sets and dictionaries, and collection classes (a `List<T>`, dictionary or
  set subclass, or any type implementing `ICollection<T>` or `IDictionary<TKey, TValue>`),
  also as the type `Get<T>` returns;
- non-public properties under `BindNonPublicProperties`, explicit interface implementations
  among them, reached through `UnsafeAccessor` in the types a call that may set the option
  names. Elsewhere the option fails with `NotSupportedException` rather than leave those
  properties unbound.

A failure is upstream's `InvalidOperationException` with upstream's message. An instance
whose run-time type the generator did not see, or cannot name, fails with
`NotSupportedException` rather than bind as another type, and a type the program declares
but generated code cannot name gets warning NWCFG013. Where it differs from upstream:
`CultureInfo` resolves cultures as desktop .NET does with invariant globalization.
`GetValue<T>` converts the same types, and enums the generator sees it read. A non-generic
call whose type the generator cannot see, such as a `Type` held in a variable or an instance
typed `object`, gets warning NWCFG012: it binds the types other calls bind and fails with
`NotSupportedException` for any other. Dynamic reflection binding is rejected explicitly.

Smaller differences from desktop .NET:

- `Get(typeof(...))` of a static class fails with `NotSupportedException`, where .NET throws
  `InvalidOperationException`, and of a type nested in an open generic type it fails where
  .NET binds the type.
- A `Bind` the generator cannot see, of a boxed value or of a collection the program binds only
  as a property, fails rather than binds.
- `GetValue<T>` of a non-nullable struct that no converter reads throws
  `NotSupportedException`, where .NET throws `NullReferenceException`.
- A class that implements two `ICollection<T>` binds through the one the compiler lists first,
  where .NET takes the first that reflection returns.
