// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NetWasm.Extensions.Generators;
using NetWasm.Microsoft.Extensions.DependencyInjection.Generator;
using LoggerMessageGenerator = Microsoft.Extensions.Logging.Generators.LoggerMessageGenerator;

namespace NetWasm.Microsoft.Extensions.DependencyInjection.Tests;

/// <summary>The generators write for the library family a project references, and refuse a project with both.</summary>
public sealed class LibraryFamilyTests
{
    // The contracts the generators look for, under one family's root namespace.
    private const string Contracts = """
        namespace ROOT.DependencyInjection
        {
            public interface IServiceCollection { }
            public static class ServiceCollectionServiceExtensions
            {
                public static IServiceCollection AddSingleton<TService, TImplementation>(this IServiceCollection services) => services;
                public static IServiceCollection AddKeyedSingleton<TService, TImplementation>(
                    this IServiceCollection services, object serviceKey) => services;
            }
            public static class KeyedService { public static object AnyKey { get; } = new(); }
        }
        namespace ROOT.Logging
        {
            public enum LogLevel { Trace, Debug, Information }
            public interface ILogger { }
            [System.AttributeUsage(System.AttributeTargets.Method)]
            public sealed class LoggerMessageAttribute : System.Attribute
            {
                public LoggerMessageAttribute(int eventId, LogLevel level, string message) { }
            }
        }
        """;

    // What only a port declares.
    private const string PortMarker = "namespace ROOT.DependencyInjection { internal interface IGeneratedActivator { } }";

    private const string Program = """
        using ROOT.DependencyInjection;
        namespace Fixture
        {
            public interface IClock { }
            public sealed class Clock : IClock { }
            public static class Composition
            {
                public static void Configure(IServiceCollection services)
                {
                    services.AddSingleton<IClock, Clock>();
                    services.AddKeyedSingleton<IClock, Clock>(KeyedService.AnyKey);
                }
            }
            public static partial class Messages
            {
                [ROOT.Logging.LoggerMessage(1, ROOT.Logging.LogLevel.Information, "Started")]
                public static partial void Started(ROOT.Logging.ILogger logger);
            }
        }
        """;

    private const string DropIn = "Microsoft.Extensions";
    private const string Mirror = "NetWasm.Extensions";

    [Theory]
    [InlineData(DropIn)]
    [InlineData(Mirror)]
    public void BothGeneratorsWriteForTheFamilyThePortBelongsTo(string root)
    {
        var (text, errors) = Run(Library("Contracts", root, isPort: true), root);

        Assert.Empty(errors);
        Assert.Contains($"using {root}.DependencyInjection;", text, StringComparison.Ordinal);
        Assert.Contains($"using {root}.DependencyInjection.Generated;", text, StringComparison.Ordinal);
        Assert.Contains($"global::{root}.DependencyInjection.Generated.GeneratedActivationRegistry.Register(", text, StringComparison.Ordinal);
        Assert.Contains($"global::{root}.DependencyInjection.KeyedService.AnyKey", text, StringComparison.Ordinal);
        Assert.Contains($"global::{root}.Logging.LoggerMessage.Define", text, StringComparison.Ordinal);
        Assert.Contains($"global::{root}.Logging.LogLevel.Information", text, StringComparison.Ordinal);

        // The other family's names, as code: the generator's own name, in its GeneratedCode attribute, contains one.
        var other = root == DropIn ? Mirror : DropIn;
        Assert.DoesNotContain($"global::{other}.", text, StringComparison.Ordinal);
        Assert.DoesNotContain($"using {other}.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ProjectWithNoPortKeepsTheDropInNames()
    {
        var (text, errors) = Run(Library("Contracts", DropIn, isPort: false), DropIn);

        Assert.Empty(errors);
        Assert.Contains("using Microsoft.Extensions.DependencyInjection;", text, StringComparison.Ordinal);
        Assert.Contains("global::Microsoft.Extensions.Logging.LoggerMessage.Define", text, StringComparison.Ordinal);
    }

    // On desktop a program can use a mirror and Microsoft's own packages, which bring their own generator.
    [Fact]
    public void MicrosoftsOwnPackagesBesideAMirrorAreLeftAlone()
    {
        MetadataReference[] references =
            [.. Library("Microsofts", DropIn, isPort: false), .. Library("Mirrors", Mirror, isPort: true)];

        var (text, errors) = Run(references, DropIn);

        Assert.Empty(errors);
        Assert.Empty(text);
    }

    [Fact]
    public void ProjectWithBothPortsIsAnErrorThatNamesBoth()
    {
        MetadataReference[] references =
            [.. Library("DropInPort", DropIn, isPort: true), .. Library("MirrorPort", Mirror, isPort: true)];

        var (_, errors) = Run(references, Mirror);

        Assert.Equal(2, errors.Length);
        Assert.All(errors, error =>
        {
            Assert.Equal("NWDI023", error.Id);
            Assert.Contains("NetWasm.Microsoft.Extensions.* (assembly DropInPort 0.0.0.0)", error.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
            Assert.Contains("NetWasm.Extensions.* (assembly MirrorPort 0.0.0.0)", error.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        });
    }

    [Fact]
    public void ReaderRejectsNoCompilation() =>
        Assert.Throws<ArgumentNullException>(() => new LibraryFamilyReader().Read(null!));

    [Fact]
    public void ActorsRejectMissingNames()
    {
        var names = new DependencyInjectionNames(LibraryFamily.Mirror);
        Assert.Throws<ArgumentNullException>(() => new DependencyInjectionNames(null!));
        Assert.Throws<ArgumentNullException>(() => new OpenGenericServiceKeyPolicy(null!));
        var invocationNames = new InvocationNameReader();
        var callNames = new DependencyInjectionCallNamePolicy();
        var enclosing = new EnclosingMethodReader();
        var callSites = new GenericCallSiteReader(invocationNames, enclosing);
        Assert.Throws<ArgumentNullException>(() => new RegistrationInvocationReader(null!, invocationNames, callNames, enclosing, callSites));
        Assert.Throws<ArgumentNullException>(() => new RegistrationInvocationReader(names, null!, callNames, enclosing, callSites));
        Assert.Throws<ArgumentNullException>(() => new RegistrationInvocationReader(names, invocationNames, null!, enclosing, callSites));
        Assert.Throws<ArgumentNullException>(() => new RegistrationInvocationReader(names, invocationNames, callNames, null!, callSites));
        Assert.Throws<ArgumentNullException>(() => new RegistrationInvocationReader(names, invocationNames, callNames, enclosing, null!));
        Assert.Throws<ArgumentNullException>(() => new GeneratedCatalogRegistrationEmitter(null!));
        Assert.Throws<ArgumentNullException>(() => new OpenGenericActivationClosurePlanner(null!, new OpenGenericServiceKeyPolicy(names)));
        Assert.Throws<ArgumentNullException>(() => new OpenGenericActivationClosurePlanner(names, null!));
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData("\"a\"", "\"a\"", true)]
    [InlineData("\"a\"", "\"b\"", false)]
    [InlineData(null, "\"a\"", false)]
    [InlineData("\"a\"", null, false)]
    [InlineData("ANY", "\"a\"", true)]
    [InlineData("ANY", null, false)]
    [InlineData("\"a\"", "ANY", true)]
    [InlineData(null, "ANY", false)]
    public void KeyPolicyKnowsItsFamilysAnyKey(string? template, string? request, bool expected)
    {
        var names = new DependencyInjectionNames(LibraryFamily.Mirror);

        Assert.Equal(expected, new OpenGenericServiceKeyPolicy(names).Matches(Expression(template), Expression(request)));

        string? Expression(string? key) => key == "ANY" ? names.AnyKeyExpression : key;
    }

    private static (string Text, Diagnostic[] Errors) Run(MetadataReference[] references, string root)
    {
        var compilation = Compile("Program", Program.Replace("ROOT", root), references);
        var driver = CSharpGeneratorDriver
            .Create(new NetWasmDependencyInjectionGenerator().AsSourceGenerator(), new LoggerMessageGenerator().AsSourceGenerator())
            .RunGenerators(compilation);
        var result = driver.GetRunResult();
        return (
            string.Join('\n', result.GeneratedTrees.Select(tree => tree.ToString())),
            result.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray());
    }

    private static MetadataReference[] Library(string name, string root, bool isPort)
    {
        var source = (Contracts + (isPort ? "\n" + PortMarker : string.Empty)).Replace("ROOT", root);
        using var stream = new MemoryStream();
        var emitted = Compile(name, source, []).Emit(stream);
        Assert.True(emitted.Success, string.Join('\n', emitted.Diagnostics));
        return [MetadataReference.CreateFromImage(stream.ToArray())];
    }

    private static CSharpCompilation Compile(string name, string source, MetadataReference[] references) =>
        CSharpCompilation.Create(
            name,
            [CSharpSyntaxTree.ParseText(source)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), .. references],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
}
