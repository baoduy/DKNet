using System.Globalization;
using System.Linq;
using Shouldly;
using Xunit;

namespace SlimBus.Generators.Tests;

public class DiagnosticTests
{
    private const string EmptyApi = """
        namespace MyApi
        {
        }
        """;

    [Fact]
    public void Run_WithNoGenerateDtoForEntity_ReportsDKCRUDGEN001()
    {
        const string domain = """
            using System;
            using DKNet.EfCore.Abstractions.Attributes;
            using DKNet.EfCore.Abstractions.Entities;

            namespace MyDomain
            {
                public class Product : IEntity<Guid>
                {
                    [CrudCreate]
                    public Product(string name) => Name = name;

                    public Guid Id { get; private set; }
                    public string Name { get; private set; } = string.Empty;
                }
            }
            """;

        var (_, diagnostics, _) = GeneratorTestHelper.Run(domain, EmptyApi);

        diagnostics.ShouldContain(d => d.Id == "DKCRUDGEN001");
    }

    [Fact]
    public void Run_WithNoGenerateDtoForEntity_EmitsNothingForThatEntity()
    {
        const string domain = """
            using System;
            using DKNet.EfCore.Abstractions.Attributes;
            using DKNet.EfCore.Abstractions.Entities;

            namespace MyDomain
            {
                public class Product : IEntity<Guid>
                {
                    [CrudCreate]
                    public Product(string name) => Name = name;

                    public Guid Id { get; private set; }
                    public string Name { get; private set; } = string.Empty;
                }
            }
            """;

        var (_, diagnostics, result) = GeneratorTestHelper.Run(domain, EmptyApi);

        diagnostics.Count(d => d.Id == "DKCRUDGEN001").ShouldBe(1);
        var text = GeneratorTestHelper.GeneratedText(result);
        text.ShouldNotContain("CreateProductRequest");
        text.ShouldNotContain("DeleteProductRequest");
    }

    [Fact]
    public void Run_WithMultipleGenerateDtoForEntity_ReportsDKCRUDGEN002()
    {
        const string domain = """
            using System;
            using DKNet.EfCore.Abstractions.Attributes;
            using DKNet.EfCore.Abstractions.Entities;

            namespace MyDomain
            {
                public class Product : IEntity<Guid>
                {
                    [CrudCreate]
                    public Product(string name) => Name = name;

                    public Guid Id { get; private set; }
                    public string Name { get; private set; } = string.Empty;
                }
            }
            """;

        const string api = """
            using DKNet.EfCore.DtoGenerator;
            using MyDomain;

            namespace MyApi
            {
                [GenerateDto(typeof(Product))]
                public partial record ProductDto;

                [GenerateDto(typeof(Product))]
                public partial record ProductSummaryDto;
            }
            """;

        var (_, diagnostics, _) = GeneratorTestHelper.Run(domain, api);

        diagnostics.ShouldContain(d => d.Id == "DKCRUDGEN002");
    }

    [Fact]
    public void Run_WithMoreThanOneCrudCreateMember_ReportsDKCRUDGEN003()
    {
        const string domain = """
            using System;
            using DKNet.EfCore.Abstractions.Attributes;
            using DKNet.EfCore.Abstractions.Entities;

            namespace MyDomain
            {
                public class Product : IEntity<Guid>
                {
                    [CrudCreate]
                    public Product(string name) => Name = name;

                    [CrudCreate]
                    public static Product CreateDefault() => new Product("default");

                    public Guid Id { get; private set; }
                    public string Name { get; private set; } = string.Empty;
                }
            }
            """;

        const string api = """
            using DKNet.EfCore.DtoGenerator;
            using MyDomain;

            namespace MyApi
            {
                [GenerateDto(typeof(Product))]
                public partial record ProductDto;
            }
            """;

        var (_, diagnostics, _) = GeneratorTestHelper.Run(domain, api);

        diagnostics.ShouldContain(d => d.Id == "DKCRUDGEN003");
    }

    [Fact]
    public void Run_WithNonPublicCrudMember_ReportsDKCRUDGEN004()
    {
        const string domain = """
            using System;
            using DKNet.EfCore.Abstractions.Attributes;
            using DKNet.EfCore.Abstractions.Entities;

            namespace MyDomain
            {
                public class Product : IEntity<Guid>
                {
                    public Product(string name) => Name = name;

                    [CrudUpdate]
                    internal void Rename(string name) => Name = name;

                    public Guid Id { get; private set; }
                    public string Name { get; private set; } = string.Empty;
                }
            }
            """;

        const string api = """
            using DKNet.EfCore.DtoGenerator;
            using MyDomain;

            namespace MyApi
            {
                [GenerateDto(typeof(Product))]
                public partial record ProductDto;
            }
            """;

        var (_, diagnostics, _) = GeneratorTestHelper.Run(domain, api);

        diagnostics.ShouldContain(d => d.Id == "DKCRUDGEN004");
    }

    [Theory]
    [InlineData("[CrudUpdate]\n                    internal void Rename(string name) => Name = name;", "DKCRUDGEN004")]
    [InlineData("[CrudUpdate]\n                    [CrudAction]\n                    public void Rename(string name) => Name = name;", "DKCRUDGEN007")]
    public void Run_WithOnlyARejectedCrudMember_ReportsItAndStillEmitsTheEntityDeleteRequest(string member, string id)
    {
        var domain = $$"""
            using System;
            using DKNet.EfCore.Abstractions.Attributes;
            using DKNet.EfCore.Abstractions.Entities;

            namespace MyDomain
            {
                public class Product : IEntity<Guid>
                {
                    public Product(string name) => Name = name;

                    {{member}}

                    public Guid Id { get; private set; }
                    public string Name { get; private set; } = string.Empty;
                }
            }
            """;

        const string api = """
            using DKNet.EfCore.DtoGenerator;
            using MyDomain;

            namespace MyApi
            {
                [GenerateDto(typeof(Product))]
                public partial record ProductDto;
            }
            """;

        var (_, diagnostics, result) = GeneratorTestHelper.Run(domain, api);

        diagnostics.Count(d => d.Id == id).ShouldBe(1);
        var text = GeneratorTestHelper.GeneratedText(result);
        text.ShouldNotContain("RenameProductRequest");
        text.ShouldContain("record DeleteProductRequest");
    }

    [Fact]
    public void Run_WithNonPublicCrudCreateConstructor_ReportsDKCRUDGEN004AndEmitsNoCreateRequest()
    {
        const string domain = """
            using System;
            using DKNet.EfCore.Abstractions.Attributes;
            using DKNet.EfCore.Abstractions.Entities;

            namespace MyDomain
            {
                public class Product : IEntity<Guid>
                {
                    [CrudCreate]
                    internal Product(string name) => Name = name;

                    [CrudUpdate]
                    public void Rename(string name) => Name = name;

                    public Guid Id { get; private set; }
                    public string Name { get; private set; } = string.Empty;
                }
            }
            """;

        const string api = """
            using DKNet.EfCore.DtoGenerator;
            using MyDomain;

            namespace MyApi
            {
                [GenerateDto(typeof(Product))]
                public partial record ProductDto;
            }
            """;

        var (_, diagnostics, result) = GeneratorTestHelper.Run(domain, api);

        var diagnostic = diagnostics.Single(d => d.Id == "DKCRUDGEN004");
        diagnostic.GetMessage(CultureInfo.InvariantCulture)
            .ShouldBe("Member 'Product..ctor' is marked [CrudCreate]/[CrudUpdate] but is not public");
        var text = GeneratorTestHelper.GeneratedText(result);
        text.ShouldNotContain("CreateProductRequest");
        text.ShouldContain("RenameProductRequest");
    }

    [Fact]
    public void Run_WithMemberMarkedBothUpdateAndAction_ReportsDKCRUDGEN007NamingTheMethod()
    {
        const string domain = """
            using System;
            using DKNet.EfCore.Abstractions.Attributes;
            using DKNet.EfCore.Abstractions.Entities;

            namespace MyDomain
            {
                public class Order : IEntity<Guid>
                {
                    [CrudCreate]
                    public Order(string customer) => Customer = customer;

                    [CrudUpdate]
                    [CrudAction]
                    public void Approve() => Status = "Approved";

                    public Guid Id { get; private set; }
                    public string Customer { get; private set; } = string.Empty;
                    public string Status { get; private set; } = string.Empty;
                }
            }
            """;

        const string api = """
            using DKNet.EfCore.DtoGenerator;
            using MyDomain;

            namespace MyApi
            {
                [GenerateDto(typeof(Order))]
                public partial record OrderDto;
            }
            """;

        var (_, diagnostics, result) = GeneratorTestHelper.Run(domain, api);

        var diagnostic = diagnostics.Single(d => d.Id == "DKCRUDGEN007");
        var message = diagnostic.GetMessage(CultureInfo.InvariantCulture);
        message.ShouldContain("Order");
        message.ShouldContain("Approve");

        // Both-annotations is never silently resolved in favour of either: the member is emitted as
        // neither an update nor an action (spec §3.8 / R4).
        var text = GeneratorTestHelper.GeneratedText(result);
        text.ShouldNotContain("ApproveOrderRequest");
    }

    [Fact]
    public void Run_WithUpdateAndActionSegmentCollision_ReportsDKCRUDGEN008NamingBothMembers()
    {
        const string domain = """
            using System;
            using DKNet.EfCore.Abstractions.Attributes;
            using DKNet.EfCore.Abstractions.Entities;

            namespace MyDomain
            {
                public class Product : IEntity<Guid>
                {
                    [CrudCreate]
                    public Product(string name) => Name = name;

                    [CrudUpdate]
                    public void ChangePrice(decimal price) { }

                    [CrudUpdate]
                    public void Discontinue() => Name = "(discontinued)";

                    [CrudAction("discontinue")]
                    public void Retire() => Name = "(retired)";

                    public Guid Id { get; private set; }
                    public string Name { get; private set; } = string.Empty;
                }
            }
            """;

        const string api = """
            using DKNet.EfCore.DtoGenerator;
            using MyDomain;

            namespace MyApi
            {
                [GenerateDto(typeof(Product))]
                public partial record ProductDto;
            }
            """;

        var (_, diagnostics, _) = GeneratorTestHelper.Run(domain, api);

        var diagnostic = diagnostics.Single(d => d.Id == "DKCRUDGEN008");
        var message = diagnostic.GetMessage(CultureInfo.InvariantCulture);
        message.ShouldContain("Discontinue");
        message.ShouldContain("Retire");
        message.ShouldContain("discontinue");
    }

    [Fact]
    public void Run_WithTwoActionsSegmentCollision_ReportsDKCRUDGEN008RegardlessOfVerb()
    {
        // Spec Appendix B.3: the §5 collision scenario only pairs an action against an update member; two
        // actions colliding must fire the same diagnostic, and it is an error irrespective of the verbs
        // involved (here POST vs. PATCH).
        const string domain = """
            using System;
            using DKNet.EfCore.Abstractions.Attributes;
            using DKNet.EfCore.Abstractions.Entities;

            namespace MyDomain
            {
                public class Product : IEntity<Guid>
                {
                    [CrudCreate]
                    public Product(string name) => Name = name;

                    [CrudAction("archive")]
                    public void Discontinue() => Name = "(discontinued)";

                    [CrudAction("archive", Verb = CrudActionVerb.Patch)]
                    public void Retire() => Name = "(retired)";

                    public Guid Id { get; private set; }
                    public string Name { get; private set; } = string.Empty;
                }
            }
            """;

        const string api = """
            using DKNet.EfCore.DtoGenerator;
            using MyDomain;

            namespace MyApi
            {
                [GenerateDto(typeof(Product))]
                public partial record ProductDto;
            }
            """;

        var (_, diagnostics, _) = GeneratorTestHelper.Run(domain, api);

        var diagnostic = diagnostics.Single(d => d.Id == "DKCRUDGEN008");
        var message = diagnostic.GetMessage(CultureInfo.InvariantCulture);
        message.ShouldContain("Discontinue");
        message.ShouldContain("Retire");
        message.ShouldContain("archive");
    }

    [Fact]
    public void Run_WithUpdateMemberNamedDelete_ReportsDKCRUDGEN009NamingTheMember()
    {
        // R1/R2: "Delete" is GetById/GetList/Create/Delete's own reserved route name; an [CrudUpdate]
        // member reusing it collides even though it resolves to a distinct route SEGMENT ("{id}/delete"),
        // so DKCRUDGEN008 (segment collision) does not fire here — only DKCRUDGEN009 (name collision).
        const string domain = """
            using System;
            using DKNet.EfCore.Abstractions.Attributes;
            using DKNet.EfCore.Abstractions.Entities;

            namespace MyDomain
            {
                public class Product : IEntity<Guid>
                {
                    [CrudCreate]
                    public Product(string name) => Name = name;

                    [CrudUpdate]
                    public void ChangePrice(decimal price) { }

                    [CrudUpdate]
                    public void Delete(string reason) => Name = reason;

                    public Guid Id { get; private set; }
                    public string Name { get; private set; } = string.Empty;
                }
            }
            """;

        const string api = """
            using DKNet.EfCore.DtoGenerator;
            using MyDomain;

            namespace MyApi
            {
                [GenerateDto(typeof(Product))]
                public partial record ProductDto;
            }
            """;

        var (_, diagnostics, _) = GeneratorTestHelper.Run(domain, api);

        diagnostics.ShouldNotContain(d => d.Id == "DKCRUDGEN008");
        var diagnostic = diagnostics.Single(d => d.Id == "DKCRUDGEN009");
        var message = diagnostic.GetMessage(CultureInfo.InvariantCulture);
        message.ShouldContain("Entity 'Product'");
        // Quoted '{1}' is the offending member's own name; the descriptor's boilerplate also lists the bare,
        // unquoted word "Delete" among the reserved names, so only the quoted form pins THIS member.
        message.ShouldContain("route named 'Delete'");
    }

    [Fact]
    public void Run_WithActionMemberNamedGetList_ReportsDKCRUDGEN009NamingTheMember()
    {
        // Same rule (R1/R2), exercised on an [CrudAction] member instead of [CrudUpdate], and against a
        // different reserved name — proves the check isn't special-cased to "Delete" or to update members.
        const string domain = """
            using System;
            using DKNet.EfCore.Abstractions.Attributes;
            using DKNet.EfCore.Abstractions.Entities;

            namespace MyDomain
            {
                public class Order : IEntity<Guid>
                {
                    [CrudCreate]
                    public Order(string customer) => Customer = customer;

                    [CrudAction]
                    public void GetList() => Status = "Listed";

                    public Guid Id { get; private set; }
                    public string Customer { get; private set; } = string.Empty;
                    public string Status { get; private set; } = string.Empty;
                }
            }
            """;

        const string api = """
            using DKNet.EfCore.DtoGenerator;
            using MyDomain;

            namespace MyApi
            {
                [GenerateDto(typeof(Order))]
                public partial record OrderDto;
            }
            """;

        var (_, diagnostics, _) = GeneratorTestHelper.Run(domain, api);

        var diagnostic = diagnostics.Single(d => d.Id == "DKCRUDGEN009");
        var message = diagnostic.GetMessage(CultureInfo.InvariantCulture);
        message.ShouldContain("Entity 'Order'");
        message.ShouldContain("route named 'GetList'");
    }

    [Fact]
    public void Run_WithTwoActionOverloadsKeptApartOnlyByExplicitSegments_ReportsDKCRUDGEN009NotDKCRUDGEN008()
    {
        // R2: the route NAME is the member's own C# name verbatim — unaffected by an explicit [CrudAction]
        // segment. Two "Approve" overloads with distinct explicit segments never collide on SEGMENT
        // (DKCRUDGEN008 does not fire) but both resolve to the same NAME, "Approve" (DKCRUDGEN009 does).
        const string domain = """
            using System;
            using DKNet.EfCore.Abstractions.Attributes;
            using DKNet.EfCore.Abstractions.Entities;

            namespace MyDomain
            {
                public class Order : IEntity<Guid>
                {
                    [CrudCreate]
                    public Order(string customer) => Customer = customer;

                    [CrudAction("approve-plain")]
                    public void Approve() => Status = "Approved";

                    [CrudAction("approve-with-note")]
                    public void Approve(string note) => Status = "Approved: " + note;

                    public Guid Id { get; private set; }
                    public string Customer { get; private set; } = string.Empty;
                    public string Status { get; private set; } = string.Empty;
                }
            }
            """;

        const string api = """
            using DKNet.EfCore.DtoGenerator;
            using MyDomain;

            namespace MyApi
            {
                [GenerateDto(typeof(Order))]
                public partial record OrderDto;
            }
            """;

        var (_, diagnostics, _) = GeneratorTestHelper.Run(domain, api);

        diagnostics.ShouldNotContain(d => d.Id == "DKCRUDGEN008");
        var diagnostic = diagnostics.Single(d => d.Id == "DKCRUDGEN009");
        var message = diagnostic.GetMessage(CultureInfo.InvariantCulture);
        message.ShouldContain("Entity 'Order'");
        message.ShouldContain("route named 'Approve'");
    }

    [Fact]
    public void Run_WithEntityNotImplementingIEntity_ReportsDKCRUDGEN006()
    {
        const string domain = """
            using DKNet.EfCore.Abstractions.Attributes;

            namespace MyDomain
            {
                public class Product
                {
                    [CrudCreate]
                    public Product(string name) => Name = name;

                    public string Name { get; private set; } = string.Empty;
                }
            }
            """;

        const string api = """
            using DKNet.EfCore.DtoGenerator;
            using MyDomain;

            namespace MyApi
            {
                [GenerateDto(typeof(Product))]
                public partial record ProductDto;
            }
            """;

        var (_, diagnostics, _) = GeneratorTestHelper.Run(domain, api);

        diagnostics.ShouldContain(d => d.Id == "DKCRUDGEN006");
    }
}
