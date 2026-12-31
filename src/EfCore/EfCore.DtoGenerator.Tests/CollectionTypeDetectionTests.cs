// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace EfCore.DtoGenerator.Tests;

/// <summary>
///     DRK-2917: <c>DtoGenerator.IsCollectionType</c> matches exactly the property types an emitted <c>= [];</c>
///     compiles for — arrays and the seven generic collection definitions — by type identity, and nothing else:
///     not the set interfaces, not a dictionary, not the non-generic <c>IEnumerable</c>, not a class deriving
///     <c>List&lt;T&gt;</c>, not a user type that happens to be named <c>List&lt;T&gt;</c>.
/// </summary>
public class CollectionTypeDetectionTests
{
    #region Methods

    [Theory]
    [InlineData("int[]", true)]
    [InlineData("System.Collections.Generic.IEnumerable<int>", true)]
    [InlineData("System.Collections.Generic.IList<int>", true)]
    [InlineData("System.Collections.Generic.ICollection<int>", true)]
    [InlineData("System.Collections.Generic.IReadOnlyList<int>", true)]
    [InlineData("System.Collections.Generic.IReadOnlyCollection<int>", true)]
    [InlineData("System.Collections.Generic.List<int>", true)]
    [InlineData("System.Collections.Generic.HashSet<int>", true)]
    [InlineData("System.Collections.Generic.ISet<int>", false)]
    [InlineData("System.Collections.Generic.IReadOnlySet<int>", false)]
    [InlineData("System.Collections.Generic.Dictionary<int, int>", false)]
    [InlineData("System.Collections.IEnumerable", false)]
    [InlineData("Probe.IntList", false)]
    [InlineData("Probe.List<int>", false)]
    [InlineData("string", false)]
    [InlineData("int", false)]
    public void IsCollectionType_PropertyType_MatchesOnlyCollectionExpressionTargets(string propertyType, bool expected)
    {
        // Arrange
        var compilation = CSharpCompilation.Create(
            "CollectionTypeProbe",
            [
                CSharpSyntaxTree.ParseText($$"""
                    namespace Probe
                    {
                        public class List<T> { }
                        public class IntList : System.Collections.Generic.List<int> { }
                        public class Holder { public {{propertyType}} Value { get; set; } = default!; }
                    }
                    """),
            ],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();
        var property = compilation.GetTypeByMetadataName("Probe.Holder")!.GetMembers("Value").OfType<IPropertySymbol>().Single();

        // Act
        var isCollection = DKNet.EfCore.DtoGenerator.DtoGenerator.IsCollectionType(property);

        // Assert
        isCollection.ShouldBe(expected);
    }

    #endregion
}
