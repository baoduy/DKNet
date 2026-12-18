using NetArchTest.Rules;

namespace FluentValidation.Extensions.Tests.Architecture;

/// <summary>D15 / spec §3b: the package depends on FluentValidation only — no ASP.NET Core, no other DKNet package.</summary>
public class PackageDependencyTests
{
    private static readonly System.Reflection.Assembly Package = typeof(InputSafetyErrorCodes).Assembly;

    [Fact]
    public void Package_ReferencesNoAspNetCoreAndNoOtherDKNetAssembly() =>
        Package.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .Where(n => n.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
                        || n.StartsWith("DKNet.", StringComparison.Ordinal))
            .ShouldBeEmpty();

    [Fact]
    public void Package_TypesDependOnNoAspNetCoreNamespace() =>
        Types.InAssembly(Package).ShouldNot().HaveDependencyOn("Microsoft.AspNetCore").GetResult().IsSuccessful
            .ShouldBeTrue();
}
