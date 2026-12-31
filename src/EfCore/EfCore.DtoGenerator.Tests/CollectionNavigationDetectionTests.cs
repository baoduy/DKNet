// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Immutable;
using System.IO;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace EfCore.DtoGenerator.Tests;

/// <summary>
///     DRK-2917 reproduction: <c>DtoGenerator</c> must treat <c>IReadOnlyCollection&lt;T&gt;</c>,
///     <c>IReadOnlyList&lt;T&gt;</c> and <c>HashSet&lt;T&gt;</c> as collections, exactly like <c>List&lt;T&gt;</c>.
///     Entity-collection navigations of those shapes are omitted from DTOs under the default
///     <c>IgnoreComplexType</c> and from <c>[RaisesEvent]</c> payloads; kept collections get <c>= []</c>.
///     <c>ISet&lt;T&gt;</c>/<c>IReadOnlySet&lt;T&gt;</c> (not collection-expression targets) keep today's output.
///     Both generators run over inline source, as in a real build; assertions read the generated text.
/// </summary>
public class CollectionNavigationDetectionTests
{
    #region Constants

    private const string AttributesSource = """
        using System;

        namespace DKNet.EfCore.DtoGenerator
        {
            [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
            internal sealed class GenerateDtoAttribute(Type entityType) : Attribute
            {
                public Type EntityType { get; } = entityType;
                public bool IgnoreComplexType { get; set; }
            }
        }

        namespace DKNet.EfCore.Abstractions.Events
        {
            [Flags]
            public enum EventOperations { Created = 1 }

            [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
            public sealed class RaisesEventAttribute(string label, EventOperations operations) : Attribute
            {
                public string Label { get; } = label;
                public EventOperations Operations { get; } = operations;
            }
        }
        """;

    private const string ProbeSource = """
        using System.Collections.Generic;
        using DKNet.EfCore.Abstractions.Events;
        using DKNet.EfCore.DtoGenerator;

        namespace Probe.Entities
        {
            public class Child
            {
                public int Id { get; set; }
            }

            [RaisesEvent("Kids", EventOperations.Created)]
            public class Parent
            {
                public int Id { get; set; }
                public List<Child> ListKids { get; set; } = [];
                public IReadOnlyCollection<Child> RoKids { get; set; } = [];
                public IReadOnlyList<Child> RoListKids { get; set; } = [];
                public HashSet<Child> SetKids { get; set; } = [];
                public ISet<Child> ISetKids { get; set; } = new HashSet<Child>();
                public IReadOnlySet<Child> RoSetKids { get; set; } = new HashSet<Child>();
                public IReadOnlyList<string> Tags { get; set; } = [];
                public IReadOnlyList<string>? OptionalTags { get; set; }
            }
        }

        namespace Probe.Dtos
        {
            [GenerateDto(typeof(Probe.Entities.Parent))]
            public partial record ParentDto;

            [GenerateDto(typeof(Probe.Entities.Parent), IgnoreComplexType = false)]
            public partial record ParentFullDto;
        }
        """;

    private static readonly Lazy<IReadOnlyDictionary<string, string>> Generated = new(RunGenerators);

    #endregion

    #region Methods

    [Theory]
    [InlineData("ListKids")] // D1
    [InlineData("RoKids")] // D2
    [InlineData("RoListKids")] // D3
    [InlineData("SetKids")] // D4
    public void DefaultDto_EntityCollectionNavigation_IsOmitted(string propertyName)
    {
        // Act
        var source = SourceOf("ParentDto");

        // Assert - the scalar beside it proves the DTO was generated
        source.ShouldContain("    public int Id { get; init; }\n", Case.Sensitive);
        source.ShouldNotContain($" {propertyName} {{", Case.Sensitive);
    }

    [Theory]
    [InlineData("    public List<Child> ListKids { get; init; } = [];\n")] // D1
    [InlineData("    public IReadOnlyCollection<Child> RoKids { get; init; } = [];\n")] // D2
    [InlineData("    public IReadOnlyList<Child> RoListKids { get; init; } = [];\n")] // D3
    [InlineData("    public HashSet<Child> SetKids { get; init; } = [];\n")] // D4
    public void IgnoreComplexTypeFalseDto_EntityCollectionNavigation_IsEmittedWithEmptyInitializer(string expectedLine)
    {
        // Act
        var source = SourceOf("ParentFullDto");

        // Assert
        source.ShouldContain(expectedLine, Case.Sensitive);
    }

    [Fact]
    public void DefaultDto_ScalarReadOnlyList_IsKeptWithEmptyInitializer()
    {
        // Act
        var source = SourceOf("ParentDto");

        // Assert - D5
        source.ShouldContain("    public IReadOnlyList<string> Tags { get; init; } = [];\n", Case.Sensitive);
    }

    [Theory]
    [InlineData("    public ISet<Child> ISetKids { get; init; } = null!;\n")] // D6
    [InlineData("    public IReadOnlySet<Child> RoSetKids { get; init; } = null!;\n")] // D6
    public void DefaultDto_SetInterface_KeepsTodaysNonCollectionOutput(string expectedLine)
    {
        // Act
        var source = SourceOf("ParentDto");

        // Assert
        source.ShouldContain(expectedLine, Case.Sensitive);
    }

    [Fact]
    public void DefaultDto_NullableScalarReadOnlyList_IsKeptWithoutInitializer()
    {
        // Act
        var source = SourceOf("ParentDto");

        // Assert - D7
        source.ShouldContain("    public IReadOnlyList<string>? OptionalTags { get; init; }\n", Case.Sensitive);
    }

    [Theory]
    [InlineData("ListKids")]
    [InlineData("RoKids")] // D8
    [InlineData("RoListKids")]
    [InlineData("SetKids")]
    public void RaisesEventPayload_EntityCollectionNavigation_IsOmitted(string propertyName)
    {
        // Act
        var source = SourceOf("ParentKidsCreatedEvent");

        // Assert - the scalar beside it proves the payload was generated
        source.ShouldContain("    public int Id { get; init; }\n", Case.Sensitive);
        source.ShouldNotContain($" {propertyName} {{", Case.Sensitive);
    }

    #endregion

    #region Internals

    /// <summary>Returns the generated source whose hint name contains <paramref name="typeName"/> + '.'.</summary>
    private static string SourceOf(string typeName) =>
        Generated.Value.Single(s => s.Key.Contains($"{typeName}.", StringComparison.Ordinal)).Value
            .Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>
    /// Runs <c>RaisesEventValidator</c> and <c>DtoGenerator</c> together over <see cref="ProbeSource"/>,
    /// asserts the input and the generated output compile, and returns the generated sources by hint name.
    /// </summary>
    private static IReadOnlyDictionary<string, string> RunGenerators()
    {
        var compilation = CSharpCompilation.Create(
            "CollectionProbe",
            [
                CSharpSyntaxTree.ParseText("global using System;"),
                CSharpSyntaxTree.ParseText(AttributesSource),
                CSharpSyntaxTree.ParseText(ProbeSource),
            ],
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(ImmutableArray<>).Assembly.Location),
            ],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));
        compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new DKNet.EfCore.DtoGenerator.RaisesEventValidator().AsSourceGenerator(),
            new DKNet.EfCore.DtoGenerator.DtoGenerator().AsSourceGenerator());
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();

        return output.SyntaxTrees.Skip(compilation.SyntaxTrees.Length)
            .ToDictionary(t => Path.GetFileName(t.FilePath), t => t.ToString());
    }

    #endregion
}
