// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace EfCore.DtoGenerator.Tests;

/// <summary>
///     DRK-2644 acceptance tests — <c>DtoGenerator</c> finds <c>[GenerateDto]</c> targets by the attribute's
///     resolved metadata name <c>DKNet.EfCore.DtoGenerator.GenerateDtoAttribute</c>, whatever its spelling, and
///     ignores a same-named attribute from another namespace. The remaining facts characterize target discovery
///     that must survive the switch to <c>ForAttributeWithMetadataName</c>: the unresolved-<c>typeof</c>
///     fallback, an attribute with no arguments, and <c>null</c> <c>Exclude</c>/<c>Include</c> arguments.
///     Every probe drives the generator in-process over an in-memory compilation and reads its output by hint
///     name (<c>&lt;DtoName&gt;.g.cs</c>).
/// </summary>
public class GenerateDtoAttributeMatchingTests
{
    #region Constants

    /// <summary>
    /// Minimal stand-in for the real (internal) <c>GenerateDtoAttribute</c>: same metadata name, constructor and
    /// the property lists these probes pass.
    /// </summary>
    private const string GenerateDtoAttributeSource = """
        namespace DKNet.EfCore.DtoGenerator
        {
            internal sealed class GenerateDtoAttribute(System.Type entityType) : System.Attribute
            {
                public System.Type EntityType { get; } = entityType;
                public string[] Exclude { get; set; } = [];
                public string[] Include { get; set; } = [];
            }
        }
        """;

    private const string CustomerEntitySource = """
        namespace Probe.Entities
        {
            public class Customer
            {
                public int CustomerId { get; set; }

                public int LoyaltyPoints { get; set; }
            }
        }
        """;

    /// <summary>A DTO bound to the real attribute — proves the generator ran in a probe that expects absence.</summary>
    private const string AnchorDtoSource = """
        using DKNet.EfCore.DtoGenerator;

        namespace Probe.Dtos
        {
            [GenerateDto(typeof(Probe.Entities.Customer))]
            public partial record AnchorDto;
        }
        """;

    private const string CustomerIdMember = "public int CustomerId { get; init; }";

    private const string LoyaltyPointsMember = "public int LoyaltyPoints { get; init; }";

    private static readonly MetadataReference[] References = new[]
        {
            typeof(object), typeof(Enumerable), typeof(ImmutableArray<>),
        }
        .Select(t => (MetadataReference)MetadataReference.CreateFromFile(t.Assembly.Location))
        .ToArray();

    #endregion

    #region Methods

    [Fact]
    public void AliasedGenerateDto_UsingAliasDirective_GeneratesDtoMembers()
    {
        // Arrange - D1: the attribute is applied through a using alias, so its syntax text is "Dto"
        const string dtoSource = """
            using Dto = DKNet.EfCore.DtoGenerator.GenerateDtoAttribute;

            namespace Probe.Dtos
            {
                [Dto(typeof(Probe.Entities.Customer))]
                public partial record AliasedCustomerDto;
            }
            """;

        // Act
        var run = Generate(CustomerEntitySource, dtoSource);

        // Assert
        run.Exception.ShouldBeNull();
        run.Sources.ShouldContainKey("AliasedCustomerDto.g.cs");
        run.Sources["AliasedCustomerDto.g.cs"].ShouldContain(CustomerIdMember);
        run.Sources["AliasedCustomerDto.g.cs"].ShouldContain(LoyaltyPointsMember);
    }

    [Fact]
    public void ForeignNamespaceGenerateDto_SameShortName_GeneratesNoDto()
    {
        // Arrange - D2: an unrelated GenerateDtoAttribute in another namespace, next to a real one (the anchor)
        const string foreignAttributeSource = """
            using System;

            namespace Other
            {
                [AttributeUsage(AttributeTargets.Class)]
                internal sealed class GenerateDtoAttribute : Attribute
                {
                    public GenerateDtoAttribute(Type entityType) => EntityType = entityType;
                    public Type EntityType { get; }
                }
            }
            """;
        const string foreignDtoSource = """
            namespace Probe.Dtos
            {
                [Other.GenerateDto(typeof(Probe.Entities.Customer))]
                public partial record ForeignCustomerDto;
            }
            """;

        // Act
        var run = Generate(CustomerEntitySource, foreignAttributeSource, foreignDtoSource, AnchorDtoSource);

        // Assert
        run.Exception.ShouldBeNull();
        run.Sources.ShouldContainKey("AnchorDto.g.cs");
        run.Sources["AnchorDto.g.cs"].ShouldContain(CustomerIdMember);
        run.Sources.ShouldNotContainKey("ForeignCustomerDto.g.cs");
    }

    [Theory]
    [InlineData("using DKNet.EfCore.DtoGenerator;", "GenerateDto")]
    [InlineData("using DKNet.EfCore.DtoGenerator;", "GenerateDtoAttribute")]
    [InlineData("", "DKNet.EfCore.DtoGenerator.GenerateDto")]
    [InlineData("", "DKNet.EfCore.DtoGenerator.GenerateDtoAttribute")]
    [InlineData("", "global::DKNet.EfCore.DtoGenerator.GenerateDto")]
    public void SupportedSpelling_OfRealAttribute_GeneratesDtoMembers(string usingDirective, string attributeName)
    {
        // Arrange - D3 / rule R1: every spelling that binds to DKNet.EfCore.DtoGenerator.GenerateDtoAttribute
        var dtoSource = $$"""
            {{usingDirective}}

            namespace Probe.Dtos
            {
                [{{attributeName}}(typeof(Probe.Entities.Customer))]
                public partial record SpelledCustomerDto;
            }
            """;

        // Act
        var run = Generate(CustomerEntitySource, dtoSource);

        // Assert
        run.Exception.ShouldBeNull();
        run.Sources.ShouldContainKey("SpelledCustomerDto.g.cs");
        run.Sources["SpelledCustomerDto.g.cs"].ShouldContain(CustomerIdMember);
        run.Sources["SpelledCustomerDto.g.cs"].ShouldContain(LoyaltyPointsMember);
    }

    [Fact]
    public void UnresolvedTypeOf_UniqueClassWithThatName_GeneratesDtoForThatClass()
    {
        // Arrange - D5: Probe.Entities is not imported, so typeof(Customer) is CS0246; the generator falls back
        // to the only class named Customer in the compilation
        const string dtoSource = """
            using DKNet.EfCore.DtoGenerator;

            namespace Probe.Dtos
            {
                [GenerateDto(typeof(Customer))]
                public partial record FallbackCustomerDto;
            }
            """;

        // Act
        var run = Generate(CustomerEntitySource, dtoSource);

        // Assert
        run.Exception.ShouldBeNull();
        run.Sources.ShouldContainKey("FallbackCustomerDto.g.cs");
        run.Sources["FallbackCustomerDto.g.cs"].ShouldContain(CustomerIdMember);
        run.Sources["FallbackCustomerDto.g.cs"].ShouldContain(LoyaltyPointsMember);
    }

    [Fact]
    public void UnresolvedTypeOf_AmbiguousClassName_GeneratesNoDto()
    {
        // Arrange - D6: two classes named Customer, neither namespace imported, so the fallback cannot choose
        const string secondCustomerSource = """
            namespace Probe.Legacy
            {
                public class Customer
                {
                    public int LegacyId { get; set; }
                }
            }
            """;
        const string dtoSource = """
            using DKNet.EfCore.DtoGenerator;

            namespace Probe.Dtos
            {
                [GenerateDto(typeof(Customer))]
                public partial record AmbiguousCustomerDto;
            }
            """;

        // Act
        var run = Generate(CustomerEntitySource, secondCustomerSource, dtoSource, AnchorDtoSource);

        // Assert
        run.Exception.ShouldBeNull();
        run.Sources.ShouldContainKey("AnchorDto.g.cs");
        run.Sources.ShouldNotContainKey("AmbiguousCustomerDto.g.cs");
    }

    [Fact]
    public void UnresolvedTypeOf_NoClassWithThatName_GeneratesNoDto()
    {
        // Arrange - D6: typeof names a type that exists nowhere in the compilation
        const string dtoSource = """
            using DKNet.EfCore.DtoGenerator;

            namespace Probe.Dtos
            {
                [GenerateDto(typeof(Ghost))]
                public partial record GhostDto;
            }
            """;

        // Act
        var run = Generate(CustomerEntitySource, dtoSource, AnchorDtoSource);

        // Assert
        run.Exception.ShouldBeNull();
        run.Sources.ShouldContainKey("AnchorDto.g.cs");
        run.Sources.ShouldNotContainKey("GhostDto.g.cs");
    }

    [Fact]
    public void GenerateDtoWithEmptyParentheses_GeneratesNoDtoAndDoesNotThrow()
    {
        // D7: [GenerateDto()] has an empty argument list
        AssertArgumentlessDtoSkippedAndOthersGenerate("[GenerateDto()]");
    }

    [Fact]
    public void GenerateDtoWithoutArgumentList_GeneratesNoDtoAndDoesNotThrow()
    {
        // D7: bare [GenerateDto] has no argument list at all
        AssertArgumentlessDtoSkippedAndOthersGenerate("[GenerateDto]");
    }

    [Theory]
    [InlineData("Exclude")]
    [InlineData("Include")]
    public void NullPropertyList_TreatedAsEmpty_GeneratesEveryEntityMember(string argumentName)
    {
        // Arrange - D8: Exclude = null / Include = null is an empty set, so no member is filtered out
        var dtoSource = $$"""
            using DKNet.EfCore.DtoGenerator;

            namespace Probe.Dtos
            {
                [GenerateDto(typeof(Probe.Entities.Customer), {{argumentName}} = null)]
                public partial record NullListCustomerDto;
            }
            """;

        // Act
        var run = Generate(CustomerEntitySource, dtoSource);

        // Assert
        run.Exception.ShouldBeNull();
        run.Sources.ShouldContainKey("NullListCustomerDto.g.cs");
        run.Sources["NullListCustomerDto.g.cs"].ShouldContain(CustomerIdMember);
        run.Sources["NullListCustomerDto.g.cs"].ShouldContain(LoyaltyPointsMember);
    }

    #endregion

    #region Internals

    /// <summary>
    /// D7 probe: <paramref name="attributeUsage"/> carries no entity type (CS7036 in user code). The generator must
    /// skip that type only — no exception, and the anchor DTO in the same compilation still generates.
    /// </summary>
    private static void AssertArgumentlessDtoSkippedAndOthersGenerate(string attributeUsage)
    {
        // Arrange
        var dtoSource = $$"""
            using DKNet.EfCore.DtoGenerator;

            namespace Probe.Dtos
            {
                {{attributeUsage}}
                public partial record ArgumentlessDto;
            }
            """;

        // Act
        var run = Generate(CustomerEntitySource, dtoSource, AnchorDtoSource);

        // Assert
        run.Exception.ShouldBeNull();
        run.Sources.ShouldContainKey("AnchorDto.g.cs");
        run.Sources["AnchorDto.g.cs"].ShouldContain(CustomerIdMember);
        run.Sources.ShouldNotContainKey("ArgumentlessDto.g.cs");
    }

    /// <summary>
    /// Runs <c>DtoGenerator</c> over the attribute stub plus <paramref name="sources"/> and returns the generated
    /// sources keyed by hint name, with any exception the generator threw. Input compile errors are allowed on
    /// purpose: the unresolved-<c>typeof</c> and argumentless probes are CS0246 / CS7036 in user code.
    /// </summary>
    private static (Dictionary<string, string> Sources, Exception? Exception) Generate(params string[] sources)
    {
        var compilation = CSharpCompilation.Create(
            "ProbeCompilation",
            sources.Prepend(GenerateDtoAttributeSource).Select(s => CSharpSyntaxTree.ParseText(s)),
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));

        var generator = new DKNet.EfCore.DtoGenerator.DtoGenerator().AsSourceGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [generator], optionsProvider: new EmptyAnalyzerConfigOptionsProvider());
        var result = driver.RunGenerators(compilation).GetRunResult().Results.Single();

        var generated = result.GeneratedSources.ToDictionary(s => s.HintName, s => s.SourceText.ToString());
        return (generated, result.Exception);
    }

    private sealed class EmptyAnalyzerConfigOptionsProvider : AnalyzerConfigOptionsProvider
    {
        private static readonly AnalyzerConfigOptions Empty = new EmptyAnalyzerConfigOptions();

        public override AnalyzerConfigOptions GlobalOptions => Empty;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => Empty;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => Empty;
    }

    private sealed class EmptyAnalyzerConfigOptions : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            value = string.Empty;
            return false;
        }
    }

    #endregion
}
