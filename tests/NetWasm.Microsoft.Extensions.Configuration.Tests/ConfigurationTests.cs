// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TUnit.Assertions;
using TUnit.Core;

namespace NetWasm.Microsoft.Extensions.Configuration.Tests;

public sealed class ConfigurationTests
{
    [Test]
    public async Task LayeredProvidersExposeSectionsAndLastProviderWins()
    {
        using var json = new MemoryStream(Encoding.UTF8.GetBytes("{\"Service\":{\"Name\":\"json\",\"Ports\":[80,443]}}"));
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new[]
            {
                new KeyValuePair<string, string?>("Service:Name", "memory"),
                new KeyValuePair<string, string?>("Service:Enabled", "true"),
            })
            .AddJsonStream(json)
            .AddCommandLine(new[] { "--Service:Name=command" })
            .Build();

        await Assert.That(configuration["Service:Name"]).IsEqualTo("command");
        await Assert.That(configuration["Service:Enabled"]).IsEqualTo("true");
        await Assert.That(configuration["Service:Ports:0"]).IsEqualTo("80");
        await Assert.That(configuration.GetSection("Service").Key).IsEqualTo("Service");
        await Assert.That(configuration.GetSection("Service").GetSection("Name").Value).IsEqualTo("command");
    }

    [Test]
    public async Task CommandLineMappingsAndEnvironmentTransformationAreSupported()
    {
        IConfigurationRoot commandLine = new ConfigurationBuilder()
            .AddCommandLine(new[] { "-p", "8080", "--Feature__Name=on" }, new Dictionary<string, string>
            {
                ["-p"] = "Server:Port",
            })
            .Build();

        await Assert.That(commandLine["Server:Port"]).IsEqualTo("8080");
        await Assert.That(commandLine["Feature__Name"]).IsEqualTo("on");
        const string environmentName = "NETWASM_CONFIGURATION_TEST__VALUE";
        Environment.SetEnvironmentVariable(environmentName, "environment");
        try
        {
            IConfigurationRoot environment = new ConfigurationBuilder().AddEnvironmentVariables("NETWASM_CONFIGURATION_TEST__").Build();
            await Assert.That(environment["VALUE"]).IsEqualTo("environment");
        }
        finally
        {
            Environment.SetEnvironmentVariable(environmentName, null);
        }
#if NETWASM
        await Assert.That(global::Microsoft.Extensions.Configuration.EnvironmentVariables.EnvironmentVariablesConfigurationSource.DefaultTransformation("A__B")).IsEqualTo("A:B");
        await Assert.That(global::Microsoft.Extensions.Configuration.EnvironmentVariables.EnvironmentVariablesConfigurationSource.ColonAndDotTransformation("A___B__C")).IsEqualTo("A.B:C");
#endif
    }

    [Test]
    public async Task JsonStreamRejectsNonObjectAndReloadTokenFiresForManualSet()
    {
        bool reloaded = false;
        using var json = new MemoryStream(Encoding.UTF8.GetBytes("[]"));
        bool malformed = false;
        try
        {
            _ = new ConfigurationBuilder().AddJsonStream(json).Build();
        }
        catch (FormatException)
        {
            malformed = true;
        }

        IConfigurationRoot configuration = new ConfigurationBuilder().AddInMemoryCollection().Build();
        using IDisposable registration = configuration.GetReloadToken().RegisterChangeCallback(_ => reloaded = true, null);
        configuration["Reloaded"] = "yes";
        configuration.Reload();

        await Assert.That(malformed).IsTrue();
        await Assert.That(reloaded).IsTrue();
        await Assert.That(configuration["Reloaded"]).IsEqualTo("yes");
    }

    [Test]
    public async Task GeneratedBindingCreatesNestedNullableAndCollectionValues()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new[]
            {
                new KeyValuePair<string, string?>("Settings:Name", "netwasm"),
                new KeyValuePair<string, string?>("Settings:RetryCount", "3"),
                new KeyValuePair<string, string?>("Settings:Child:Enabled", "true"),
                new KeyValuePair<string, string?>("Settings:Tags:0", "one"),
                new KeyValuePair<string, string?>("Settings:Tags:1", "two"),
            })
            .Build();

        Settings? settings = configuration.GetSection("Settings").Get<Settings>();

        await Assert.That(settings).IsNotNull();
        await Assert.That(settings!.Name).IsEqualTo("netwasm");
        await Assert.That(settings.RetryCount).IsEqualTo(3);
        await Assert.That(settings.Child.Enabled).IsTrue();
        await Assert.That(settings.Tags.Length).IsEqualTo(2);
        await Assert.That(settings.Tags[1]).IsEqualTo("two");
    }

    [Test]
    public async Task GeneratedBindingFeedsOptionsConfiguration()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new[]
            {
                new KeyValuePair<string, string?>("Name", "configured"),
                new KeyValuePair<string, string?>("RetryCount", "7"),
            })
            .Build();
        var services = new ServiceCollection();
        services.Configure<Settings>(configuration);

        using var provider = services.BuildServiceProvider();
        Settings settings = provider.GetRequiredService<IOptions<Settings>>().Value;

        await Assert.That(settings.Name).IsEqualTo("configured");
        await Assert.That(settings.RetryCount).IsEqualTo(7);
    }

    [Test]
    public async Task GeneratedBindingPreservesValuesForMissingKeys()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new[]
            {
                new KeyValuePair<string, string?>("Name", "updated"),
            })
            .Build();

        DefaultedSettings created = configuration.Get<DefaultedSettings>()!;
        var existing = new DefaultedSettings { RetryCount = 9 };
        configuration.Bind(existing);

        await Assert.That(created.Name).IsEqualTo("updated");
        await Assert.That(created.RetryCount).IsEqualTo(5);
        await Assert.That(created.Child.Enabled).IsTrue();
        await Assert.That(created.Tags.Length).IsEqualTo(1);
        await Assert.That(existing.Name).IsEqualTo("updated");
        await Assert.That(existing.RetryCount).IsEqualTo(9);
        await Assert.That(existing.Child.Enabled).IsTrue();
        await Assert.That(existing.Tags.Length).IsEqualTo(1);
    }

    // A bound type may mark members obsolete, under any diagnostic id. The generated binding names each one, and
    // must not raise the obsoletion again: this project treats warnings as errors.
    [Test]
    public async Task GeneratedBindingBindsObsoleteMembersWithoutWarnings()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new[]
            {
                new KeyValuePair<string, string?>("Old", "3"),
                new KeyValuePair<string, string?>("Legacy", "kept"),
                new KeyValuePair<string, string?>("Retired:Label", "child"),
            })
            .Build();

        ObsoleteSettings settings = configuration.Get<ObsoleteSettings>()!;

#pragma warning disable CS0612, CS0618, FIX0002
        await Assert.That(settings.Old).IsEqualTo(3);
        await Assert.That(settings.Legacy).IsEqualTo("kept");
        await Assert.That(settings.Retired.Label).IsEqualTo("child");
#pragma warning restore CS0612, CS0618, FIX0002
    }

    [Test]
    public async Task GeneratedBindingClearsNullableValuesForEmptyAndExplicitNullKeys()
    {
        IConfiguration emptyValue = new ConfigurationBuilder()
            .AddInMemoryCollection(new[]
            {
                new KeyValuePair<string, string?>("RetryCount", string.Empty),
            })
            .Build();
        IConfiguration nullValue = new ConfigurationBuilder()
            .AddInMemoryCollection(new[]
            {
                new KeyValuePair<string, string?>("RetryCount", null),
            })
            .Build();
        IConfiguration missingValue = new ConfigurationBuilder().AddInMemoryCollection().Build();
        var fromEmpty = new NullableDefaultSettings();
        var fromNull = new NullableDefaultSettings();
        var fromMissing = new NullableDefaultSettings();

        emptyValue.Bind(fromEmpty);
        nullValue.Bind(fromNull);
        missingValue.Bind(fromMissing);

        int? emptyWithDefault = emptyValue.GetValue<int?>("RetryCount", 5);
        int? missingWithDefault = missingValue.GetValue<int?>("RetryCount", 5);

        await Assert.That(fromEmpty.RetryCount).IsNull();
        await Assert.That(fromNull.RetryCount).IsNull();
        await Assert.That(fromMissing.RetryCount).IsEqualTo(5);
        await Assert.That(emptyWithDefault).IsNull();
        await Assert.That(missingWithDefault).IsEqualTo(5);
    }

    // Each value converts as upstream's TypeConverter for its type converts it from an invariant string.
    [Test]
    public async Task BindingConvertsValuesAsTheirTypeConvertersDo()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new[]
            {
                new KeyValuePair<string, string?>("Mode", "fast"),
                new KeyValuePair<string, string?>("Access", "Read, Write"),
                new KeyValuePair<string, string?>("ModeNumber", "2"),
                new KeyValuePair<string, string?>("MaybeMode", string.Empty),
                new KeyValuePair<string, string?>("Started", "2026-11-14T10:20:30+02:00"),
                new KeyValuePair<string, string?>("When", "2026-11-14 10:20:30"),
                new KeyValuePair<string, string?>("Day", "2026-11-14"),
                new KeyValuePair<string, string?>("Time", "10:20:30"),
                new KeyValuePair<string, string?>("Span", "1.02:03:04"),
                new KeyValuePair<string, string?>("Id", " 6f9619ff-8b86-d011-b42d-00c04fc964ff "),
                new KeyValuePair<string, string?>("Link", "/relative/path"),
                new KeyValuePair<string, string?>("Version", "1.2.3.4"),
                new KeyValuePair<string, string?>("Letter", "x"),
                new KeyValuePair<string, string?>("Hex", "0x1F"),
                new KeyValuePair<string, string?>("Small", " -5 "),
                new KeyValuePair<string, string?>("Big", "18446744073709551615"),
                new KeyValuePair<string, string?>("Ratio", "1.5e3"),
                new KeyValuePair<string, string?>("Money", "12.75"),
                new KeyValuePair<string, string?>("Bytes", "AQID"),
                new KeyValuePair<string, string?>("Flag", " True "),
            })
            .Build();

        ValueSettings settings = configuration.Get<ValueSettings>()!;

        await Assert.That(settings.Mode).IsEqualTo(Mode.Fast);
        await Assert.That(settings.Access).IsEqualTo(Access.Read | Access.Write);
        await Assert.That(settings.ModeNumber).IsEqualTo(Mode.Fast);
        await Assert.That(settings.MaybeMode).IsNull();
        await Assert.That(settings.Started).IsEqualTo(new DateTimeOffset(2026, 11, 14, 10, 20, 30, TimeSpan.FromHours(2)));
        await Assert.That(settings.When).IsEqualTo(new DateTime(2026, 11, 14, 10, 20, 30));
        await Assert.That(settings.Day).IsEqualTo(new DateOnly(2026, 11, 14));
        await Assert.That(settings.Time).IsEqualTo(new TimeOnly(10, 20, 30));
        await Assert.That(settings.Span).IsEqualTo(new TimeSpan(1, 2, 3, 4));
        await Assert.That(settings.Id).IsEqualTo(new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff"));
        await Assert.That(settings.Link!.IsAbsoluteUri).IsFalse();
        await Assert.That(settings.Link.OriginalString).IsEqualTo("/relative/path");
        await Assert.That(settings.Version).IsEqualTo(new Version(1, 2, 3, 4));
        await Assert.That(settings.Letter).IsEqualTo('x');
        await Assert.That(settings.Hex).IsEqualTo(31);
        await Assert.That(settings.Small).IsEqualTo((sbyte)-5);
        await Assert.That(settings.Big).IsEqualTo(ulong.MaxValue);
        await Assert.That(settings.Ratio).IsEqualTo(1500f);
        await Assert.That(settings.Money).IsEqualTo(12.75m);
        await Assert.That(settings.Bytes.Length).IsEqualTo(3);
        await Assert.That(settings.Bytes[2]).IsEqualTo((byte)3);
        await Assert.That(settings.Flag).IsTrue();
    }

    // A dictionary binds each child by its key, converted to the key type, into the dictionary the property holds.
    [Test]
    public async Task BindingFillsDictionariesByKey()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new[]
            {
                new KeyValuePair<string, string?>("Limits:x", "1"),
                new KeyValuePair<string, string?>("Limits:y", "2"),
                new KeyValuePair<string, string?>("Children:first:Enabled", "true"),
                new KeyValuePair<string, string?>("Names:7", "seven"),
                new KeyValuePair<string, string?>("ByMode:Slow", "careful"),
            })
            .Build();
        var existing = new DictionarySettings();
        existing.Limits["kept"] = 9;

        configuration.Bind(existing);
        DictionarySettings created = configuration.Get<DictionarySettings>()!;

        await Assert.That(existing.Limits.Count).IsEqualTo(3);
        await Assert.That(existing.Limits["kept"]).IsEqualTo(9);
        await Assert.That(existing.Limits["y"]).IsEqualTo(2);
        await Assert.That(created.Limits.Count).IsEqualTo(2);
        await Assert.That(created.Children["first"].Enabled).IsTrue();
        await Assert.That(created.Names![7]).IsEqualTo("seven");
        await Assert.That(created.ByMode[Mode.Slow]).IsEqualTo("careful");
    }

    // GetValue converts as binding does, and fails as upstream's binder does, naming the value, its path and the type.
    [Test]
    public async Task GetValueConvertsAndReportsAValueItCannotConvert()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new[]
            {
                new KeyValuePair<string, string?>("App:Mode", "SLOW"),
                new KeyValuePair<string, string?>("App:MaybeMode", string.Empty),
                new KeyValuePair<string, string?>("App:Timeout", "00:00:05"),
                new KeyValuePair<string, string?>("App:Retries", "many"),
            })
            .Build();
        IConfigurationSection app = configuration.GetSection("App");

        await Assert.That(app.GetValue<Mode>("Mode")).IsEqualTo(Mode.Slow);
        await Assert.That(app.GetValue<Mode?>("MaybeMode")).IsNull();
        await Assert.That(app.GetValue<TimeSpan>("Timeout")).IsEqualTo(TimeSpan.FromSeconds(5));
        string? message = null;
        try { _ = app.GetValue<int>("Retries"); }
        catch (InvalidOperationException error) { message = error.Message; }
        await Assert.That(message).IsEqualTo("Failed to convert configuration value 'many' at 'App:Retries' to type 'System.Int32'.");
    }

    [Test]
    public async Task GeneratedBindingSupportsInheritedAndObjectCollectionProperties()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new[]
        {
            new KeyValuePair<string, string?>("Name", "derived"),
            new KeyValuePair<string, string?>("Children:0:Enabled", "true"),
        }).Build();
        DerivedSettings settings = configuration.Get<DerivedSettings>()!;
        await Assert.That(settings.Name).IsEqualTo("derived");
        await Assert.That(settings.Children.Count).IsEqualTo(1);
        await Assert.That(settings.Children[0].Enabled).IsTrue();
    }

    [Test]
    public async Task GeneratedBindUpdatesExistingNestedObjectWithoutDroppingSiblings()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new[]
        {
            new KeyValuePair<string, string?>("Child:Enabled", "false"),
        }).Build();
        var settings = new NestedDefaults();
        configuration.Bind(settings);
        await Assert.That(settings.Child.Enabled).IsFalse();
        await Assert.That(settings.Child.Label).IsEqualTo("retained");
    }

    [Test]
    public async Task ConfigurationManagerAddsProvidersWithoutReplayingStreamsOrStalingSections()
    {
        using var json = new MemoryStream(Encoding.UTF8.GetBytes("{\"First\":\"json\"}"));
        using var manager = new ConfigurationManager();
        manager.AddJsonStream(json);
        IConfigurationSection retained = manager.GetSection("First");
        manager.Sources.Add(new global::Microsoft.Extensions.Configuration.Memory.MemoryConfigurationSource
        {
            InitialData = new[] { new KeyValuePair<string, string?>("Second", "memory") },
        });
        await Assert.That(retained.Value).IsEqualTo("json");
        await Assert.That(manager["Second"]).IsEqualTo("memory");
        manager["Written"] = "yes";
        await Assert.That(manager["Written"]).IsEqualTo("yes");
    }

    [Test]
    public async Task ConfigurationManagerPublishesCoherentCollectionsBeforeReloadCallbacks()
    {
        using var manager = new ConfigurationManager();
        int expectedCount = manager.Sources.Count + 1;
        bool observedCoherentState = false;
        using IDisposable registration = ((IConfiguration)manager).GetReloadToken().RegisterChangeCallback(_ =>
        {
            observedCoherentState = manager.Sources.Count == expectedCount
                && new List<IConfigurationProvider>(((IConfigurationRoot)manager).Providers).Count == expectedCount;
            throw new InvalidOperationException("observer failure");
        }, null);

        bool callbackFailureObserved = false;
        try
        {
            manager.Sources.Add(new global::Microsoft.Extensions.Configuration.Memory.MemoryConfigurationSource
            {
                InitialData = new[] { new KeyValuePair<string, string?>("Added", "yes") },
            });
        }
        catch (Exception)
        {
            callbackFailureObserved = true;
        }

        int providerCount = new List<IConfigurationProvider>(((IConfigurationRoot)manager).Providers).Count;
        await Assert.That(callbackFailureObserved).IsTrue();
        await Assert.That(observedCoherentState).IsTrue();
        await Assert.That(providerCount).IsEqualTo(manager.Sources.Count);
        await Assert.That(manager["Added"]).IsEqualTo("yes");

        expectedCount = manager.Sources.Count;
        observedCoherentState = false;
        using (IDisposable replaceRegistration = ((IConfiguration)manager).GetReloadToken().RegisterChangeCallback(_ =>
        {
            observedCoherentState = manager.Sources.Count == expectedCount
                && new List<IConfigurationProvider>(((IConfigurationRoot)manager).Providers).Count == expectedCount;
        }, null))
        {
            manager.Sources[1] = new global::Microsoft.Extensions.Configuration.Memory.MemoryConfigurationSource();
        }
        await Assert.That(observedCoherentState).IsTrue();

        expectedCount = manager.Sources.Count - 1;
        observedCoherentState = false;
        using (IDisposable removeRegistration = ((IConfiguration)manager).GetReloadToken().RegisterChangeCallback(_ =>
        {
            observedCoherentState = manager.Sources.Count == expectedCount
                && new List<IConfigurationProvider>(((IConfigurationRoot)manager).Providers).Count == expectedCount;
        }, null))
        {
            manager.Sources.RemoveAt(1);
        }
        await Assert.That(observedCoherentState).IsTrue();

        expectedCount = 0;
        observedCoherentState = false;
        using (IDisposable clearRegistration = ((IConfiguration)manager).GetReloadToken().RegisterChangeCallback(_ =>
        {
            observedCoherentState = manager.Sources.Count == expectedCount
                && new List<IConfigurationProvider>(((IConfigurationRoot)manager).Providers).Count == expectedCount;
        }, null))
        {
            manager.Sources.Clear();
        }
        await Assert.That(observedCoherentState).IsTrue();
    }

    [Test]
    public async Task ConfigurationReloadTokenRemainsActiveAfterRegistration()
    {
        var token = new ConfigurationReloadToken();
        using IDisposable registration = token.RegisterChangeCallback(_ => { }, null);
        await Assert.That(token.ActiveChangeCallbacks).IsTrue();
    }

    [Test]
    public async Task NonPublicPropertiesBindOnlyUnderTheOption()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Private"] = "1", ["PrivateSetter"] = "2", ["Internal"] = "3", ["Base"] = "4", ["Names:0"] = "a", ["Child:Enabled"] = "true",
        }).Build();

        NonPublicSettings bound = configuration.Get<NonPublicSettings>(options => options.BindNonPublicProperties = true)!;
        await Assert.That(bound.Describe()).IsEqualTo("1 2 3 4 a True");
        NonPublicSettings publicOnly = configuration.Get<NonPublicSettings>()!;
        await Assert.That(publicOnly.Describe()).IsEqualTo("0 0 0 0  False");

        var existing = new NonPublicSettings();
        configuration.Bind(existing, options => options.BindNonPublicProperties = true);
        await Assert.That(existing.Describe()).IsEqualTo("1 2 3 4 a True");

        var services = new ServiceCollection();
        services.Configure<NonPublicSettings>(configuration, options => options.BindNonPublicProperties = true);
        using ServiceProvider provider = services.BuildServiceProvider();
        await Assert.That(provider.GetRequiredService<IOptions<NonPublicSettings>>().Value.Describe()).IsEqualTo("1 2 3 4 a True");
    }

    [Test]
    public async Task NonPublicPropertiesBindWhenALambdaHandsTheOptionsOn()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Hidden"] = "1", ["Visible"] = "2",
        }).Build();

        IndirectSettings settings = configuration.Get<IndirectSettings>(options => EnableNonPublic(options))!;
        await Assert.That(settings.Describe()).IsEqualTo("1 2");
    }

#if NETWASM
    [Test]
    public async Task NonPublicPropertiesFailWhereNoBindingCallCouldSetThem()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Hidden"] = "1",
        }).Build();

        await Assert.That(configuration.Get<GuardedSettings>()!.Describe()).IsEqualTo("0 0");
        string? failure = null;
        try { _ = Load<GuardedSettings>(configuration); }
        catch (NotSupportedException error) { failure = error.Message; }
        await Assert.That(failure).Contains("BindNonPublicProperties");
    }

    private static T? Load<T>(IConfiguration configuration) => configuration.Get<T>(options => options.BindNonPublicProperties = true);

    // Generated code can name neither a static class as a value nor a type nested in an open generic type, so a
    // non-generic call naming one compiles (warning NWCFG012) and fails as any type the generator cannot see does.
    // Desktop's reflection binder throws InvalidOperationException for the static class and binds the nested type.
    [Test]
    public async Task NonGenericCallsOnTypesGeneratedCodeCannotNameFail()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Value"] = "1",
        }).Build();

#pragma warning disable NWCFG012
        await Assert.That(FailureOf(() => configuration.Get(typeof(StaticSettings)))).IsEqualTo(nameof(NotSupportedException));
#pragma warning restore NWCFG012
        await Assert.That(FailureOf(() => OpenOuter<int>.Bind(configuration))).IsEqualTo(nameof(NotSupportedException));
    }

    private static string FailureOf(Func<object?> call)
    {
        try { return "bound " + call(); }
        catch (Exception error) { return error.GetType().Name; }
    }

    public static class StaticSettings
    {
        public static int Value { get; set; }
    }

    public sealed class OpenOuter<T>
    {
#pragma warning disable NWCFG012
        public static object? Bind(IConfiguration configuration) => configuration.Get(typeof(Nested));
#pragma warning restore NWCFG012

        public sealed class Nested
        {
            public int Value { get; set; }
        }
    }
#endif

    private static void EnableNonPublic(BinderOptions options) => options.BindNonPublicProperties = true;

    [Test]
    public async Task GetOnlyCollectionsBindInPlaceAndArraysStay()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["List:0"] = "a", ["Map:k"] = "1", ["Set:0"] = "s", ["Array:0"] = "9", ["ReadOnly:0"] = "9", ["Child:Enabled"] = "true",
        }).Build();

        GetOnlySettings settings = configuration.Get<GetOnlySettings>()!;
        await Assert.That(string.Join(",", settings.List)).IsEqualTo("keep,a");
        await Assert.That(settings.Map["keep"]).IsEqualTo(0);
        await Assert.That(settings.Map["k"]).IsEqualTo(1);
        await Assert.That(string.Join(",", settings.Set)).IsEqualTo("s");
        await Assert.That(string.Join(",", settings.Array)).IsEqualTo("1");
        await Assert.That(string.Join(",", settings.ReadOnly)).IsEqualTo("1");
        await Assert.That(settings.Child.Enabled).IsTrue();
    }

    [Test]
    public async Task StructsAndInterfacesBindThroughTheirProperties()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Point:X"] = "1", ["Point:Y"] = "2", ["Maybe:X"] = "3", ["Points:0:X"] = "4", ["Points:1:Y"] = "5",
            ["Shape:Name"] = "shape", ["Missing:Name"] = "none",
        }).Build();

        ShapeSettings settings = configuration.Get<ShapeSettings>()!;
        await Assert.That(settings.Point).IsEqualTo(new PointValue(1, 2));
        await Assert.That(settings.Maybe).IsEqualTo(new PointValue(3, 0));
        await Assert.That(string.Join(";", settings.Points)).IsEqualTo("PointValue { X = 4, Y = 0 };PointValue { X = 0, Y = 5 }");
        await Assert.That(settings.Shape.Name).IsEqualTo("shape");
        await Assert.That(configuration.GetSection("Point").Get<PointValue>()).IsEqualTo(new PointValue(1, 2));
        await Assert.That(configuration.GetSection("Absent").Get<PointValue?>()).IsNull();

        var existing = new PointValue(7, 8);
        configuration.GetSection("Point").Bind(existing);
        await Assert.That(existing).IsEqualTo(new PointValue(7, 8));

        string? failure = null;
        try { _ = configuration.Get<NullShapeSettings>(); }
        catch (InvalidOperationException error) { failure = error.Message; }
        await Assert.That(failure).IsEqualTo("Cannot create instance of type '" + typeof(IShape).FullName + "' because it is either abstract or an interface.");
    }

    [Test]
    public async Task RootsMayBeValuesCollectionsAndDictionaries()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Number"] = "42", ["Empty"] = "", ["List:0"] = "1", ["List:1"] = "2", ["Map:a"] = "1", ["Keys:1"] = "one",
        }).Build();

        await Assert.That(configuration.GetSection("Number").Get<int>()).IsEqualTo(42);
        await Assert.That(configuration.GetSection("Number").Get<int?>()).IsEqualTo(42);
        await Assert.That(configuration.GetSection("Absent").Get<int?>()).IsNull();
        await Assert.That(configuration.GetSection("Empty").Get<string>()).IsEqualTo(string.Empty);
        await Assert.That(configuration.GetSection("Number").Get<Mode>()).IsEqualTo((Mode)42);
        await Assert.That(string.Join(",", configuration.GetSection("List").Get<List<int>>()!)).IsEqualTo("1,2");
        await Assert.That(string.Join(",", configuration.GetSection("List").Get<int[]>()!)).IsEqualTo("1,2");
        await Assert.That(string.Join(",", configuration.GetSection("List").Get<IReadOnlyList<int>>()!)).IsEqualTo("1,2");
        await Assert.That(configuration.GetSection("Empty").Get<int[]>()!.Length).IsEqualTo(0);
        await Assert.That(configuration.GetSection("Map").Get<Dictionary<string, int>>()!["a"]).IsEqualTo(1);
        await Assert.That(configuration.GetSection("Keys").Get<IReadOnlyDictionary<int, string>>()![1]).IsEqualTo("one");

        var list = new List<int> { 0 };
        configuration.GetSection("List").Bind(list);
        await Assert.That(string.Join(",", list)).IsEqualTo("0,1,2");
        var settings = new Settings();
        configuration.Bind("Section", settings);
        configuration.Bind(null as Settings);
        await Assert.That(settings.Name).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task InvariantCultureReadsByNameAndDisplayName()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Empty"] = "", ["Default"] = "(Default)", ["Display"] = "Invariant Language (Invariant Country)",
        }).Build();

        await Assert.That(configuration.GetValue<System.Globalization.CultureInfo>("Empty")).IsEqualTo(System.Globalization.CultureInfo.InvariantCulture);
        await Assert.That(configuration.GetValue<System.Globalization.CultureInfo>("Default")).IsEqualTo(System.Globalization.CultureInfo.InvariantCulture);
        await Assert.That(configuration.GetValue<System.Globalization.CultureInfo>("Display")).IsEqualTo(System.Globalization.CultureInfo.InvariantCulture);
    }

    [Test]
    public async Task NonGenericEntryPointsBindTheTypesTheyName()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Child:Value"] = "v", ["Child:Extra"] = "e", ["Mode"] = "Fast", ["Name"] = "n",
        }).Build();

        var child = (EntryDerived)configuration.GetSection("Child").Get(typeof(EntryDerived))!;
        await Assert.That(child.Value + " " + child.Extra).IsEqualTo("v e");
        await Assert.That(configuration.GetSection("Missing").Get(typeof(int)) is null).IsTrue();
        EntryBase held = new EntryDerived();
        configuration.Bind("Child", (object)held);
        await Assert.That(held.Value + " " + ((EntryDerived)held).Extra).IsEqualTo("v e");
        await Assert.That(configuration.GetValue(typeof(Mode), "Mode")?.ToString()).IsEqualTo("Fast");
        await Assert.That(configuration.GetValue(typeof(EntryBase), "Name") is null).IsTrue();
        await Assert.That(configuration.GetValue(typeof(int), "Missing", 3)?.ToString()).IsEqualTo("3");
        await Assert.That(configuration.GetSection("Missing").Get(typeof(EntryPoint)) is null).IsTrue();
    }

    [Test]
    public async Task NonGenericCallsTheGeneratorCannotSeeBindTheTypesOtherCallsBind()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Child:Value"] = "v", ["Child:Extra"] = "e", ["Mode"] = "Slow", ["Point:X"] = "3", ["Point:Label"] = "p",
        }).Build();

#pragma warning disable NWCFG012
        Type childType = typeof(EntryDerived);
        var child = (EntryDerived)configuration.GetSection("Child").Get(childType)!;
        await Assert.That(child.Value + " " + child.Extra).IsEqualTo("v e");
        object held = new EntryDerived();
        configuration.Bind("Child", held);
        await Assert.That(((EntryDerived)held).Extra).IsEqualTo("e");
        object boxed = new EntryPoint();
        configuration.GetSection("Point").Bind(boxed);
        await Assert.That(((EntryPoint)boxed).X + " " + ((EntryPoint)boxed).Label).IsEqualTo("3 p");
        Type modeType = typeof(Mode);
        await Assert.That(configuration.GetValue(modeType, "Mode")?.ToString()).IsEqualTo("Slow");
#pragma warning restore NWCFG012
    }

#if NETWASM
    [Test]
    public async Task NonGenericCallsTheGeneratorCannotSeeFailLoudly()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Name"] = "n", ["Mode"] = "A",
        }).Build();

#pragma warning disable NWCFG012
        Type type = typeof(UnboundSettings);
        object instance = new UnboundSettings();
        Type valueType = typeof(UnboundMode);
        await Assert.That(Failure(() => configuration.Get(type))).Contains("UnboundSettings");
        await Assert.That(Failure(() => configuration.Bind(instance))).Contains("UnboundSettings");
        await Assert.That(Failure(() => configuration.GetValue(valueType, "Mode"))).Contains("UnboundMode");
#pragma warning restore NWCFG012
    }

    private static string? Failure(Action action)
    {
        try { action(); }
        catch (NotSupportedException error) { return error.Message; }
        return null;
    }

    public sealed class UnboundSettings
    {
        public string? Name { get; set; }
    }

    public enum UnboundMode { A }
#endif

    public class EntryBase
    {
        public string? Value { get; set; }
    }

    public sealed class EntryDerived : EntryBase
    {
        public string? Extra { get; set; }
    }

    public struct EntryPoint
    {
        public int X { get; set; }

        public string? Label { get; set; }
    }

    public sealed class Settings
    {
        public string Name { get; set; } = string.Empty;
        public int? RetryCount { get; set; }
        public SettingsChild Child { get; set; } = new();
        public string[] Tags { get; set; } = Array.Empty<string>();
    }

    public sealed class SettingsChild
    {
        public bool Enabled { get; set; }
    }

    public sealed class DefaultedSettings
    {
        public string Name { get; set; } = "original";
        public int RetryCount { get; set; } = 5;
        public SettingsChild Child { get; set; } = new() { Enabled = true };
        public string[] Tags { get; set; } = new[] { "default" };
    }

    public enum Mode { None, Slow, Fast }

    [Flags]
    public enum Access { None = 0, Read = 1, Write = 2 }

    public sealed class ValueSettings
    {
        public Mode Mode { get; set; }
        public Access Access { get; set; }
        public Mode ModeNumber { get; set; }
        public Mode? MaybeMode { get; set; } = Mode.Slow;
        public DateTimeOffset Started { get; set; }
        public DateTime When { get; set; }
        public DateOnly Day { get; set; }
        public TimeOnly Time { get; set; }
        public TimeSpan Span { get; set; }
        public Guid Id { get; set; }
        public Uri? Link { get; set; }
        public Version? Version { get; set; }
        public char Letter { get; set; }
        public int Hex { get; set; }
        public sbyte Small { get; set; }
        public ulong Big { get; set; }
        public float Ratio { get; set; }
        public decimal Money { get; set; }
        public byte[] Bytes { get; set; } = Array.Empty<byte>();
        public bool Flag { get; set; }
    }

    public sealed class DictionarySettings
    {
        public Dictionary<string, int> Limits { get; set; } = new();
        public IDictionary<string, SettingsChild> Children { get; set; } = new Dictionary<string, SettingsChild>();
        public IReadOnlyDictionary<int, string>? Names { get; set; }
        public Dictionary<Mode, string> ByMode { get; set; } = new();
    }

    public sealed class ObsoleteSettings
    {
        [Obsolete]
        public int Old { get; set; }

        [Obsolete("Use Name.", DiagnosticId = "FIX0002")]
        public string Legacy { get; set; } = string.Empty;

#pragma warning disable CS0618
        public RetiredChild Retired { get; set; } = new();
#pragma warning restore CS0618
    }

    [Obsolete("Use DetailedChild.")]
    public sealed class RetiredChild
    {
        public string Label { get; set; } = string.Empty;
    }

    public sealed class NullableDefaultSettings
    {
        public int? RetryCount { get; set; } = 5;
    }

    public class NonPublicBase
    {
        private int Base { get; set; }

        protected int BaseValue => Base;
    }

    public sealed class NonPublicSettings : NonPublicBase
    {
        private int Private { get; set; }
        public int PrivateSetter { get; private set; }
        internal int Internal { get; set; }
        private List<string> Names { get; } = new();
        private SettingsChild Child { get; set; } = new();

        public string Describe() => $"{Private} {PrivateSetter} {Internal} {BaseValue} {string.Join(",", Names)} {Child.Enabled}";
    }

    public sealed class IndirectSettings
    {
        private int Hidden { get; set; }
        public int Visible { get; private set; }

        public string Describe() => $"{Hidden} {Visible}";
    }

    public sealed class GuardedSettings
    {
        private int Hidden { get; set; }
        public int Visible { get; private set; }

        public string Describe() => $"{Hidden} {Visible}";
    }

    public sealed class GetOnlySettings
    {
        public List<string> List { get; } = new() { "keep" };
        public Dictionary<string, int> Map { get; } = new() { ["keep"] = 0 };
        public ISet<string> Set { get; } = new HashSet<string>();
        public int[] Array { get; } = { 1 };
        public IReadOnlyList<int> ReadOnly { get; } = new[] { 1 };
        public SettingsChild Child { get; } = new();
    }

    public record struct PointValue(int X, int Y);

    public interface IShape
    {
        string Name { get; set; }
    }

    public sealed class Shape : IShape
    {
        public string Name { get; set; } = string.Empty;
    }

    public sealed class ShapeSettings
    {
        public PointValue Point { get; set; }
        public PointValue? Maybe { get; set; }
        public List<PointValue> Points { get; set; } = new();
        public IShape Shape { get; set; } = new Shape();
    }

    public sealed class NullShapeSettings
    {
        public IShape? Missing { get; set; }
    }

    public class BaseSettings { public string Name { get; set; } = string.Empty; }
    public sealed class DerivedSettings : BaseSettings { public List<SettingsChild> Children { get; set; } = new(); }
    public sealed class NestedDefaults { public DetailedChild Child { get; set; } = new(); }
    public sealed class DetailedChild
    {
        public bool Enabled { get; set; } = true;
        public string Label { get; set; } = "retained";
    }
}
