using System.Xml.Linq;

namespace Fw.Extensions.Tests.RepoGuards;

/// <summary>
///     Repository guard for NuGet vulnerability auditing (architecture review DRK-2914, SEC-008). The solution relies
///     on the SDK's default NuGet audit plus <c>TreatWarningsAsErrors</c> in <c>Directory.Build.props</c>: a package
///     with a known vulnerability raises NU1901–NU1904 and fails restore, which is how a vulnerable dependency gets
///     noticed before it ships in a package. The quickest way to turn a red restore green is to silence that signal,
///     so this guard fails if any build file under <c>src/</c> does. It reads files only; it never restores or builds.
///     <para>
///         Tier-1 rule: every build file passes today. Fix a flagged advisory by moving to a patched version or
///         pinning the patched transitive version (see the override comments in <c>Directory.Packages.props</c>).
///     </para>
/// </summary>
public class NuGetAuditGuardTests
{
    #region Fields

    private static readonly string[] AuditWarnings = ["NU1901", "NU1902", "NU1903", "NU1904"];

    #endregion

    #region Methods

    /// <summary>No build file disables the audit, narrows it to direct packages, raises its threshold, or silences its warnings.</summary>
    [Fact]
    public void BuildFiles_UnderSrc_NeverSilenceNuGetAudit()
    {
        var src = Path.Combine(FindRepoRoot(), "src");
        var buildFiles = Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
            .Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                        || p.EndsWith(".props", StringComparison.OrdinalIgnoreCase)
                        || p.EndsWith(".targets", StringComparison.OrdinalIgnoreCase))
            .Where(p => !IsBuildOutput(p))
            .ToList();

        buildFiles.ShouldContain(p => Path.GetFileName(p) == "Directory.Build.props");

        var offenders = buildFiles.SelectMany(p => Offenders(p, Path.GetRelativePath(src, p))).ToList();

        offenders.ShouldBeEmpty(
            "NuGet audit is how a vulnerable dependency is caught before it ships to every consumer of these packages; " +
            "disabling it, limiting it to direct packages (a transitive advisory is still shipped), raising its level " +
            "above moderate, or adding NU1901-NU1904 to NoWarn/WarningsNotAsErrors hides the advisory instead of " +
            "fixing it. Move to the patched version instead. Offenders: " + string.Join("; ", offenders));
    }

    /// <summary>The audit warnings only fail restore while warnings are errors solution-wide.</summary>
    [Fact]
    public void DirectoryBuildProps_TreatsWarningsAsErrors()
    {
        var props = XDocument.Load(Path.Combine(FindRepoRoot(), "src", "Directory.Build.props"));

        props.Descendants("TreatWarningsAsErrors").Select(e => e.Value.Trim()).ShouldBe(
            ["true"],
            "src/Directory.Build.props must set TreatWarningsAsErrors=true exactly once: without it NU1901-NU1904 are " +
            "warnings and a vulnerable package restores and ships silently");
    }

    private static IEnumerable<string> Offenders(string path, string relativePath)
    {
        var doc = XDocument.Load(path);

        foreach (var e in doc.Descendants("NuGetAudit").Where(e => e.Value.Trim().Equals("false", StringComparison.OrdinalIgnoreCase)))
            yield return $"{relativePath}: <NuGetAudit>{e.Value.Trim()}</NuGetAudit>";

        foreach (var e in doc.Descendants("NuGetAuditMode").Where(e => e.Value.Trim().Equals("direct", StringComparison.OrdinalIgnoreCase)))
            yield return $"{relativePath}: <NuGetAuditMode>{e.Value.Trim()}</NuGetAuditMode>";

        foreach (var e in doc.Descendants("NuGetAuditLevel").Where(e => e.Value.Trim().ToLowerInvariant() is "high" or "critical"))
            yield return $"{relativePath}: <NuGetAuditLevel>{e.Value.Trim()}</NuGetAuditLevel>";

        foreach (var e in doc.Descendants().Where(e => e.Name.LocalName is "NoWarn" or "WarningsNotAsErrors"))
        {
            var silenced = e.Value.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Intersect(AuditWarnings, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (silenced.Count > 0)
                yield return $"{relativePath}: <{e.Name.LocalName}> contains {string.Join(", ", silenced)}";
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "DKNet.FW.sln"))) dir = dir.Parent;

        dir.ShouldNotBeNull("Could not locate the repo root (the directory holding src/DKNet.FW.sln) above the test output directory.");
        return dir.FullName;
    }

    private static bool IsBuildOutput(string path)
    {
        var segments = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return segments.Contains("bin") || segments.Contains("obj");
    }

    #endregion
}
