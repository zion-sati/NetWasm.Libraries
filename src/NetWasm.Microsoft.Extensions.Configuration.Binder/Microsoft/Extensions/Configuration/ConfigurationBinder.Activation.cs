// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;

namespace Microsoft.Extensions.Configuration;

// What generated binding calls where upstream's reflection binder creates an instance or meets configuration it cannot
// bind: upstream's exceptions with its messages, formatted with the type at run time.
public static partial class ConfigurationBinder
{
    private const string ErrorCannotActivateAbstractOrInterface =
        "Cannot create instance of type '{0}' because it is either abstract or an interface.";
    private const string ErrorCannotBindToConstructorParameter =
        "Cannot create instance of type '{0}' because one or more parameters cannot be bound to. Constructor parameters cannot be declared as in, out, or ref. Invalid parameters are: '{1}'";
    private const string ErrorConstructorParametersDoNotMatchProperties =
        "Cannot create instance of type '{0}' because one or more parameters cannot be bound to. Constructor parameters must have corresponding properties. Fields are not supported. Missing properties are: '{1}'";
    private const string ErrorFailedBinding = "Failed to convert configuration value '{0}' at '{1}' to type '{2}'.";
    private const string ErrorGeneralErrorWhenBinding =
        "'{0}' was set and binding has failed. The likely cause is an invalid configuration value.";
    private const string ErrorMissingConfig =
        "'{0}' was set on the provided {1}, but the following properties were not found on the instance of {2}: {3}";
    private const string ErrorMissingPublicInstanceConstructor =
        "Cannot create instance of type '{0}' because it is missing a public instance constructor.";
    private const string ErrorMultipleParameterizedConstructors =
        "Cannot create instance of type '{0}' because it has multiple public parameterized constructors.";
    private const string ErrorNonPublicPropertiesNotGenerated =
        "BindNonPublicProperties was set for '{0}', but no binding call the NetWasm configuration binding generator saw may set it for that type. Set it in a lambda passed to the Get, Bind or Configure call.";
    private const string ErrorUnseenType =
        "Cannot bind an instance of '{0}' where '{1}' binds: the NetWasm configuration binding generator binds the run-time types it saw and can name, and it did not see '{0}'.";
    private const string ErrorParameterHasNoMatchingConfig =
        "Cannot create instance of type '{0}' because parameter '{1}' has no matching config. Each parameter in the constructor that does not have a default value must have a corresponding config entry.";

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static InvalidOperationException CannotActivateAbstractOrInterface(Type type) =>
        new(Format(ErrorCannotActivateAbstractOrInterface, type));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static InvalidOperationException MissingPublicInstanceConstructor(Type type) =>
        new(Format(ErrorMissingPublicInstanceConstructor, type));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static InvalidOperationException MultipleParameterizedConstructors(Type type) =>
        new(Format(ErrorMultipleParameterizedConstructors, type));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static InvalidOperationException CannotBindToConstructorParameter(Type type, string parameter) =>
        new(Format(ErrorCannotBindToConstructorParameter, type, parameter));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static InvalidOperationException ConstructorParametersDoNotMatchProperties(Type type, string parameters) =>
        new(Format(ErrorConstructorParametersDoNotMatchProperties, type, parameters));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static InvalidOperationException ParameterHasNoMatchingConfig(Type type, string parameter) =>
        new(Format(ErrorParameterHasNoMatchingConfig, type, parameter));

    // Generated code binds non-public properties only for the types a binding call that may set
    // BindNonPublicProperties names; another call that sets it fails rather than leave them unbound.
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static NotSupportedException NonPublicPropertiesNotGenerated(Type type) =>
        new(Format(ErrorNonPublicPropertiesNotGenerated, type));

    // Upstream binds the properties of an instance's run-time type; generated code binds those of the types derived from
    // the bound type that it could name, and fails for any other.
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static NotSupportedException UnseenType(Type type, Type bound) => new(Format(ErrorUnseenType, type, bound));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static InvalidOperationException GeneralErrorWhenBinding(Exception exception) =>
        new(Format(ErrorGeneralErrorWhenBinding, nameof(BinderOptions.ErrorOnUnknownConfiguration)), exception);

    // Upstream's BindInstance for an object: it binds only a section with children. A leaf with a value it cannot
    // convert fails under ErrorOnUnknownConfiguration and is otherwise left alone.
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool HasChildren(IConfiguration configuration, BinderOptions options, Type type)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(options);
        using (IEnumerator<IConfigurationSection> children = configuration.GetChildren().GetEnumerator())
        {
            if (children.MoveNext()) return true;
        }
        if (options.ErrorOnUnknownConfiguration && configuration is IConfigurationSection { Value: { Length: > 0 } value } section)
        {
            throw new InvalidOperationException(Format(ErrorFailedBinding, value, section.Path, type));
        }
        return false;
    }

    // Upstream's BindInstance for a type a TypeConverter converts: 1 with the section's value when it has one, else 0.
    // A section with no value but children takes upstream's object path: a point that holds no instance gets one from
    // CreateInstance, as activation says (1: the caller creates it, so this returns 2 before checking; 2 to 4: it fails
    // as an abstract type or interface, a type without a public constructor or one with several parameterized ones;
    // 5: a read-only point stays empty and unchecked; 0: nothing is created), then BindProperties' check runs. For 6, an
    // object point holding an instance, this returns 3: the caller binds the instance by its run-time type.
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static int ReadValue(
        IConfiguration configuration, BinderOptions options, Type type, string? propertyKeys, int activation, out string? value, out string? path)
    {
        if (ValueIsPresent(configuration, out value, out path)) return 1;
        if (!HasChildren(configuration, options, type)) return 0;
        switch (activation)
        {
            case 1:
                return 2;
            case 2:
                throw CannotActivateAbstractOrInterface(type);
            case 3:
                throw MissingPublicInstanceConstructor(type);
            case 4:
                throw MultipleParameterizedConstructors(type);
            case 5:
                return 0;
            case 6:
                return 3;
        }
        if (options.ErrorOnUnknownConfiguration) ThrowOnUnknownConfiguration(configuration, type, propertyKeys);
        return 0;
    }

    // Upstream's BindProperties under ErrorOnUnknownConfiguration: every child must name a property, ignoring case.
    // The names come as one string, its first character the separator between them, or null for none.
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void ThrowOnUnknownConfiguration(IConfiguration configuration, Type instanceType, string? propertyKeys)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        HashSet<string>? names = null;
        List<string>? missing = null;
        foreach (IConfigurationSection child in configuration.GetChildren())
        {
            names ??= propertyKeys is { Length: > 0 }
                ? new HashSet<string>(propertyKeys.Substring(1).Split(propertyKeys[0]), StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!names.Contains(child.Key)) (missing ??= new()).Add($"'{child.Key}'");
        }
        if (missing is not null)
        {
            throw new InvalidOperationException(Format(ErrorMissingConfig,
                nameof(BinderOptions.ErrorOnUnknownConfiguration), nameof(BinderOptions), instanceType, string.Join(", ", missing)));
        }
    }

    private static string Format(string format, params object?[] arguments) => string.Format(CultureInfo.CurrentCulture, format, arguments);
}
