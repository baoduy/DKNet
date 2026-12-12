// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace EfCore.DtoGenerator.Tests;

/// <summary>
///     DRK-2644 — <c>DtoGenerator</c> reads <c>[GenerateDto]</c> arguments from the bound <c>AttributeData</c>.
///     These probes pin the argument values user code can produce only with a compile error: the generator must
///     skip or ignore them without throwing, so the rest of the compilation still generates.
/// </summary>
public class GenerateDtoAttributeArgumentTests
{
    #region Constants

    private const string AttributeAndEntitySource = """
        namespace DKNet.EfCore.DtoGenerator
        {
            internal sealed class GenerateDtoAttribute(System.Type entityType) : System.Attribute
            {
                public System.Type EntityType { get; } = entityType;
                public string[] Exclude { get; set; } = [];
            }
        }

        namespace Probe.Entities
        {
            public class Invoice
            {
                public int InvoiceId { get; set; }

                public decimal Total { get; set; }
            }
        }
        """;

    #endregion

    #region Methods

    [Fact]
    public void ExcludeWithNonArrayValue_IsIgnored_GeneratesEveryEntityMember()
    {
        // Arrange - Exclude = "Total" is CS0029 (string to string[]); it must read as no exclusion
        const string dtoSource = """
            namespace Probe.Dtos
            {
                [DKNet.EfCore.DtoGenerator.GenerateDto(typeof(Probe.Entities.Invoice), Exclude = "Total")]
                public partial record MismatchedExcludeDto;
            }
            """;

        // Act
        var (sources, exception) = Generate(dtoSource);

        // Assert
        exception.ShouldBeNull();
        sources.ShouldContainKey("MismatchedExcludeDto.g.cs");
        sources["MismatchedExcludeDto.g.cs"].ShouldContain("public int InvoiceId { get; init; }");
        sources["MismatchedExcludeDto.g.cs"].ShouldContain("public decimal Total { get; init; }");
    }

    [Fact]
    public void TypeOfArrayType_IsNotAnEntity_GeneratesNoDto()
    {
        // Arrange - typeof(Invoice[]) is not a named type, so there is no entity; ValidDto proves the run happened
        const string dtoSource = """
            namespace Probe.Dtos
            {
                [DKNet.EfCore.DtoGenerator.GenerateDto(typeof(Probe.Entities.Invoice[]))]
                public partial record ArrayEntityDto;

                [DKNet.EfCore.DtoGenerator.GenerateDto(typeof(Probe.Entities.Invoice))]
                public partial record ValidDto;
            }
            """;

        // Act
        var (sources, exception) = Generate(dtoSource);

        // Assert
        exception.ShouldBeNull();
        sources.ShouldContainKey("ValidDto.g.cs");
        sources["ValidDto.g.cs"].ShouldContain("public int InvoiceId { get; init; }");
        sources.ShouldNotContainKey("ArrayEntityDto.g.cs");
    }

    [Fact]
    public void UnresolvedQualifiedTypeOf_UniqueClassWithThatSimpleName_GeneratesDtoForThatClass()
    {
        // Arrange - brief §9 Q1: typeof(Wrong.Invoice) is CS0246; the fallback uses the simple name Invoice
        const string dtoSource = """
            namespace Probe.Dtos
            {
                [DKNet.EfCore.DtoGenerator.GenerateDto(typeof(Wrong.Invoice))]
                public partial record QualifiedFallbackDto;
            }
            """;

        // Act
        var (sources, exception) = Generate(dtoSource);

        // Assert
        exception.ShouldBeNull();
        sources.ShouldContainKey("QualifiedFallbackDto.g.cs");
        sources["QualifiedFallbackDto.g.cs"].ShouldContain("public int InvoiceId { get; init; }");
        sources["QualifiedFallbackDto.g.cs"].ShouldContain("public decimal Total { get; init; }");
    }

    #endregion

    #region Internals

    private static (Dictionary<string, string> Sources, Exception? Exception) Generate(string dtoSource)
    {
        var compilation = CSharpCompilation.Create(
            "ArgumentProbe",
            [CSharpSyntaxTree.ParseText(AttributeAndEntitySource), CSharpSyntaxTree.ParseText(dtoSource)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var result = CSharpGeneratorDriver.Create(new DKNet.EfCore.DtoGenerator.DtoGenerator())
            .RunGenerators(compilation).GetRunResult().Results.Single();
        return (result.GeneratedSources.ToDictionary(s => s.HintName, s => s.SourceText.ToString()), result.Exception);
    }

    #endregion
}
