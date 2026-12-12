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

    /// <summary>A DTO bound to a resolvable entity — proves the generator ran in a probe that expects absence.</summary>
    private const string ValidDtoSource = """
        namespace Probe.Dtos
        {
            [DKNet.EfCore.DtoGenerator.GenerateDto(typeof(Probe.Entities.Invoice))]
            public partial record ValidDto;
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
        // typeof(Invoice[]) is not a named type, so there is no entity
        AssertOnlyValidDtoGenerated("""
            namespace Probe.Dtos
            {
                [DKNet.EfCore.DtoGenerator.GenerateDto(typeof(Probe.Entities.Invoice[]))]
                public partial record ArrayEntityDto;
            }
            """);
    }

    [Fact]
    public void GenerateDtoOnMethod_IsNotATarget_GeneratesNoDtoAndDoesNotThrow()
    {
        // The probe attribute has no AttributeUsage, so it binds on a method; only types are targets
        AssertOnlyValidDtoGenerated("""
            namespace Probe.Dtos
            {
                public partial record HostDto
                {
                    [DKNet.EfCore.DtoGenerator.GenerateDto(typeof(Probe.Entities.Invoice))]
                    public void Map() { }
                }
            }
            """);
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

    /// <summary>
    /// Runs <paramref name="dtoSource"/> next to <see cref="ValidDtoSource"/> and asserts that ValidDto is the only
    /// generated file and that the generator did not throw.
    /// </summary>
    private static void AssertOnlyValidDtoGenerated(string dtoSource)
    {
        // Act
        var (sources, exception) = Generate(dtoSource, ValidDtoSource);

        // Assert
        exception.ShouldBeNull();
        sources.Keys.ShouldBe(["ValidDto.g.cs"]);
        sources["ValidDto.g.cs"].ShouldContain("public int InvoiceId { get; init; }");
    }

    private static (Dictionary<string, string> Sources, Exception? Exception) Generate(params string[] dtoSources)
    {
        var compilation = CSharpCompilation.Create(
            "ArgumentProbe",
            dtoSources.Prepend(AttributeAndEntitySource).Select(s => CSharpSyntaxTree.ParseText(s)),
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var result = CSharpGeneratorDriver.Create(new DKNet.EfCore.DtoGenerator.DtoGenerator())
            .RunGenerators(compilation).GetRunResult().Results.Single();
        return (result.GeneratedSources.ToDictionary(s => s.HintName, s => s.SourceText.ToString()), result.Exception);
    }

    #endregion
}
