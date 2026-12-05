using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace Microsoft.Extensions.Configuration;

public static partial class ConfigurationBinder
{
    // Generated code binds T as upstream's BindInstance binds a new binding point: a value converted from the
    // section's value, an object or collection created when the section has children, null otherwise.
    public static T? Get<T>(this IConfiguration configuration) => Get<T>(configuration, configureOptions: null);

    public static T? Get<T>(this IConfiguration configuration, Action<BinderOptions>? configureOptions)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var options = new BinderOptions();
        configureOptions?.Invoke(options);
        if (BinderRegistry<T>.Factory is null)
            throw new NotSupportedException("ConfigurationBinder.Get<T> requires the NetWasm configuration binding generator for this closed T.");
        return BinderRegistry<T>.Factory(configuration, options);
    }

    // Upstream's Get(Type): a new binding point of the type, its value returned, null when binding set none. NetWasm:
    // generated code binds the types calls name with typeof or as T; any other fails with NotSupportedException.
    public static object? Get(this IConfiguration configuration, Type type) => Get(configuration, type, configureOptions: null);

    public static object? Get(this IConfiguration configuration, Type type, Action<BinderOptions>? configureOptions)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(type);
        var options = new BinderOptions();
        configureOptions?.Invoke(options);
        if (TryGet(configuration, options, type, out object? value)) return value;
        throw new NotSupportedException(
            $"ConfigurationBinder.Get(Type) binds {type} only where the NetWasm configuration binding generator sees the type: pass typeof({type}) or call Get<T>.");
    }

    // Upstream's Bind(object): the instance binds as its run-time type, a read-only binding point holding it. NetWasm:
    // generated code binds the run-time types it saw; any other fails with NotSupportedException.
    public static void Bind(this IConfiguration configuration, string key, object? instance)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        configuration.GetSection(key).Bind(instance);
    }

    public static void Bind(this IConfiguration configuration, object? instance) => Bind(configuration, instance, configureOptions: null);

    public static void Bind(this IConfiguration configuration, object? instance, Action<BinderOptions>? configureOptions)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (instance is null) return;
        var options = new BinderOptions();
        configureOptions?.Invoke(options);
        if (!TryBind(configuration, options, instance))
        {
            throw new NotSupportedException(
                $"ConfigurationBinder.Bind binds an instance of {instance.GetType()} only where the NetWasm configuration binding generator sees the type: call Bind<T> with it.");
        }
    }

    public static void Bind<T>(this IConfiguration configuration, string key, T instance)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        configuration.GetSection(key).Bind(instance);
    }

    public static void Bind<T>(this IConfiguration configuration, T instance) => Bind(configuration, instance, configureOptions: null);

    // As upstream: a null instance binds nothing; any other binds as a read-only binding point holding it.
    public static void Bind<T>(this IConfiguration configuration, T instance, Action<BinderOptions>? configureOptions)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (instance is null) return;
        var options = new BinderOptions();
        configureOptions?.Invoke(options);
        if (BinderRegistry<T>.Binder is null)
            throw new NotSupportedException("ConfigurationBinder.Bind<T> requires the NetWasm configuration binding generator for this closed T.");
        BinderRegistry<T>.Binder(configuration, options, instance);
    }

    public static T? GetValue<T>(this IConfiguration configuration, string key)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return GetValue(configuration, key, default(T));
    }

    public static T GetValue<T>(this IConfiguration configuration, string key, T defaultValue)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        IConfiguration source = key.Length == 0 ? configuration : configuration.GetSection(key);
        string? value = source is IConfigurationSection section ? section.Value : configuration[key];
        if (value is null) return defaultValue;
        return ConvertValue<T>(value, (source as IConfigurationSection)?.Path ?? key)!;
    }

    // Upstream's GetValue(Type): the value at the key converted to the type, or the default without one. NetWasm: a type
    // only generated code converts, such as an enum, converts where a call names it with typeof or GetValue<T> reads it.
    public static object? GetValue(this IConfiguration configuration, Type type, string key) =>
        GetValue(configuration, type, key, defaultValue: null);

    public static object? GetValue(this IConfiguration configuration, Type type, string key, object? defaultValue)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(type);
        IConfiguration source = key.Length == 0 ? configuration : configuration.GetSection(key);
        string? value = source is IConfigurationSection section ? section.Value : configuration[key];
        return value is null ? defaultValue : ConvertValue(type, value, (source as IConfigurationSection)?.Path ?? key);
    }

    public static void Register<T>(Func<IConfiguration, BinderOptions, T?> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        BinderRegistry<T>.Factory = factory;
    }

    public static void Register<T>(Func<IConfiguration, BinderOptions, T?> factory, Action<IConfiguration, BinderOptions, T> binder)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(binder);
        BinderRegistry<T>.Factory = factory;
        BinderRegistry<T>.Binder = binder;
    }

    public static IReadOnlyList<IConfigurationSection> GetChildren(IConfiguration configuration, string key)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var result = new List<IConfigurationSection>();
        foreach (IConfigurationSection child in configuration.GetSection(key).GetChildren()) result.Add(child);
        return result;
    }

    // Upstream's BindInstance reads a section's value this way: a ConfigurationSection tells a key explicitly set to
    // null from an absent one; the configuration root has no value.
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool ValueIsPresent(IConfiguration configuration, out string? value, out string? path)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (configuration is ConfigurationSection section)
        {
            path = section.Path;
            return section.TryGetValue(key: null, out value);
        }
        if (configuration is IConfigurationSection other)
        {
            path = other.Path;
            value = other.Value;
            return value is not null;
        }
        path = null;
        value = null;
        return false;
    }

    // A section present with an empty or null value, where upstream's BindInstance creates a collection item.
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool ValueIsEmpty(IConfiguration configuration) =>
        ValueIsPresent(configuration, out string? value, out _) && string.IsNullOrEmpty(value);

    // Upstream's BindInstance appends a byte[] value's bytes to those its binding point held.
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static byte[] ConcatBytes(byte[] previous, byte[] value)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(value);
        var result = new byte[previous.Length + value.Length];
        previous.CopyTo(result, 0);
        value.CopyTo(result, previous.Length);
        return result;
    }

    // Binding by Type: what generated code binds for the types calls name with typeof or as an instance's static
    // type, and, where a call's type is unknown at build time, every type its assembly binds. Each assembly's generated
    // code adds its own.
    [EditorBrowsable(EditorBrowsableState.Never)]
    public delegate bool TypeGetter(IConfiguration configuration, BinderOptions options, Type type, out object? value);

    [EditorBrowsable(EditorBrowsableState.Never)]
    public delegate bool InstanceBinder(IConfiguration configuration, BinderOptions options, object instance);

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void RegisterTypes(TypeGetter getter, InstanceBinder binder)
    {
        ArgumentNullException.ThrowIfNull(getter);
        ArgumentNullException.ThrowIfNull(binder);
        TypeRegistry.Getters.Add(getter);
        TypeRegistry.Binders.Add(binder);
    }

    private static bool TryGet(IConfiguration configuration, BinderOptions options, Type type, out object? value)
    {
        foreach (TypeGetter getter in TypeRegistry.Getters)
        {
            if (getter(configuration, options, type, out value)) return true;
        }
        value = null;
        return false;
    }

    private static bool TryBind(IConfiguration configuration, BinderOptions options, object instance)
    {
        foreach (InstanceBinder binder in TypeRegistry.Binders)
        {
            if (binder(configuration, options, instance)) return true;
        }
        return false;
    }

    private static class TypeRegistry
    {
        internal static readonly List<TypeGetter> Getters = new();

        internal static readonly List<InstanceBinder> Binders = new();
    }

    private static class BinderRegistry<T>
    {
        internal static Func<IConfiguration, BinderOptions, T?>? Factory;

        internal static Action<IConfiguration, BinderOptions, T>? Binder;
    }
}
