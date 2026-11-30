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

    // Upstream's BindProperties under ErrorOnUnknownConfiguration: every child must name a property, ignoring case.
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void ThrowOnUnknownConfiguration(IConfiguration configuration, Type instanceType, string[] propertyNames)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var names = new HashSet<string>(propertyNames, StringComparer.OrdinalIgnoreCase);
        List<string>? missing = null;
        foreach (IConfigurationSection child in configuration.GetChildren())
        {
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
