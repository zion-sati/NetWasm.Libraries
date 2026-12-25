// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NetWasm.Extensions.Generators;
using NetWasm.Microsoft.Extensions.DependencyInjection.Generator;

namespace NetWasm.Microsoft.Extensions.DependencyInjection.Tests;

/// <summary>Which calls the generator binds: only those whose written name can matter to it.</summary>
public sealed class InvocationReadingTests
{
    private const string Chain = """
        public class Box<T> { public static void Fill() { } }
        public static class Calls
        {
            public static void Register<T>() { }
            public static void Middle<T>() => Register<T>();
            public static void Outer<T>() { System.Action act = () => Middle<T>(); act(); }
            public static void Unrelated<T>() { }
            public static void Register(int plain) { }
            public static void Run()
            {
                Outer<string>();
                Unrelated<int>();
                Register(1);
                Register<int>();
                Box<long>.Fill();
                Closing();
                Missing.Register<int>();
            }
            public static void Closing() => Run();
        }
        """;

    [Theory]
    [InlineData("GetService(1)", "GetService")]
    [InlineData("GetService<int>()", "GetService")]
    [InlineData("provider.GetService<int>()", "GetService")]
    [InlineData("provider?.GetService<int>()", "GetService")]
    [InlineData("(Get().GetService)(1)", "GetService")]
    [InlineData("provider.GetService!(1)", "GetService")]
    [InlineData("@GetService(1)", "GetService")]
    [InlineData("global::Space.Type.GetService(1)", "GetService")]
    [InlineData("factories[0](1)", null)]
    public void TheNameIsTheOneTheSourceWrites(string source, string? expected)
    {
        var invocation = SyntaxFactory.ParseExpression(source).DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().First();

        Assert.Equal(expected, new InvocationNameReader().Read(invocation));
    }

    [Theory]
    [InlineData("AddSingleton", true)]
    [InlineData("TryAddKeyedScoped", true)]
    [InlineData("KeyedTransient", true)]
    [InlineData("Describe", true)]
    [InlineData("DescribeKeyed", true)]
    [InlineData("AddHttpClient", true)]
    [InlineData("AddTypedClient", true)]
    [InlineData("AddHttpMessageHandler", true)]
    [InlineData("ConfigurePrimaryHttpMessageHandler", true)]
    [InlineData("GetService", true)]
    [InlineData("GetRequiredService", true)]
    [InlineData("GetServices", true)]
    [InlineData("GetKeyedService", true)]
    [InlineData("GetRequiredKeyedService", true)]
    [InlineData("GetKeyedServices", true)]
    [InlineData("CreateInstance", true)]
    [InlineData("GetServiceOrCreateInstance", true)]
    [InlineData("CreateFactory", true)]
    [InlineData("SingletonName", false)]
    [InlineData("WriteLine", false)]
    public void OnlyTheContainersMethodNamesMatch(string name, bool expected) =>
        Assert.Equal(expected, new DependencyInjectionCallNamePolicy().Matches(name));

    [Theory]
    [InlineData("M:Space.Type.Name``1(System.Collections.Generic.List{``0})", "Name")]
    [InlineData("M:Space.Generic`1.Name", "Name")]
    [InlineData("M:Space.Type.Name``2", "Name")]
    public void AFactKnowsTheNameItsMethodIsCalledBy(string method, string expected) =>
        Assert.Equal(expected, Fact(method).MethodName);

    [Fact]
    public void CallsAreFollowedThroughMethodsThatPassTheirTypeParametersOn()
    {
        var (compilation, invocations) = Parse(Chain);
        var bound = new CountingEnclosingMethodReader();

        var sites = new GenericCallSiteReader(new InvocationNameReader(), bound)
            .Read(compilation, invocations, [Fact("M:Calls.Register``1")]);

        // In source order. Unrelated and Fill are never bound, nor is Closing, whose Run only makes closed calls.
        Assert.Equal(
            ["M:Calls.Register``1 in Middle", "M:Calls.Middle``1 in Outer", "M:Calls.Outer``1 in Run", "M:Calls.Register``1 in Run"],
            sites.Select(site => $"{site.Target} in {site.Enclosing!.Name}"));
        Assert.Equal(4, bound.Count);
    }

    [Fact]
    public void AMemberOfAGenericTypeIsACallSite()
    {
        var (compilation, invocations) = Parse(Chain);

        var site = Assert.Single(new GenericCallSiteReader(new InvocationNameReader(), new EnclosingMethodReader())
            .Read(compilation, invocations, [Fact("M:Box`1.Fill")]));

        Assert.Equal("M:Box`1.Fill", site.Target);
        Assert.Equal("long", Assert.Single(site.TypeArguments).ToDisplayString());
    }

    [Fact]
    public void WithoutFactsNoCallIsRead()
    {
        var (compilation, invocations) = Parse(Chain);

        Assert.Empty(new GenericCallSiteReader(new UnreadableNames(), new EnclosingMethodReader()).Read(compilation, invocations, []));
    }

    [Fact]
    public void TheReadersRejectMissingInputs()
    {
        var names = new InvocationNameReader();
        var enclosing = new EnclosingMethodReader();
        var sites = new GenericCallSiteReader(names, enclosing);
        var (compilation, invocations) = Parse(Chain);
        Assert.Throws<ArgumentNullException>(() => names.Read(null!));
        Assert.Throws<ArgumentNullException>(() => enclosing.Read(null!));
        Assert.Throws<ArgumentNullException>(() => new DependencyInjectionCallNamePolicy().Matches(null!));
        Assert.Throws<ArgumentNullException>(() => new GenericCallSiteReader(null!, enclosing));
        Assert.Throws<ArgumentNullException>(() => new GenericCallSiteReader(names, null!));
        Assert.Throws<ArgumentNullException>(() => sites.Read(null!, invocations, []));
        Assert.Throws<ArgumentNullException>(() => sites.Read(compilation, invocations, null!));
    }

    private static GenericMethodFact Fact(string method) =>
        new(method, method, GenericMethodFactKind.Request, null, null, null, null, null);

    private static (Compilation Compilation, ImmutableArray<InvocationExpressionSyntax> Invocations) Parse(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var compilation = CSharpCompilation.Create(
            "Calls",
            [tree],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        return (compilation, [.. tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()]);
    }

    private sealed class CountingEnclosingMethodReader : IEnclosingMethodReader
    {
        public int Count { get; private set; }

        public IMethodSymbol? Read(IOperation operation)
        {
            Count++;
            return new EnclosingMethodReader().Read(operation);
        }
    }

    private sealed class UnreadableNames : IInvocationNameReader
    {
        public string? Read(InvocationExpressionSyntax invocation) => throw new InvalidOperationException("No call may be read.");
    }
}
