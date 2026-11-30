using System.Xml.Linq;

namespace PaySync.UnitTests;

// Reads the csproj files instead of Assembly.GetReferencedAssemblies(): the compiler
// drops unused references from metadata, so a stray ProjectReference would go unnoticed.
public class DependencyRuleTests
{
    private static readonly Dictionary<string, string[]> AllowedProjectReferences = new()
    {
        ["PaySync.Domain"] = [],
        ["PaySync.Application"] = ["PaySync.Domain"],
        ["PaySync.Infrastructure"] = ["PaySync.Application", "PaySync.Domain"],
        ["PaySync.Api"] = ["PaySync.Application", "PaySync.Infrastructure"],
    };

    // Package-like items are matched by element name only (Include, Update, Remove or any
    // other form), so none can slip through as a missing attribute or a ';' separated list.
    private static readonly string[] PackageItems =
        ["PackageReference", "GlobalPackageReference", "FrameworkReference", "Reference"];

    public static TheoryData<string> Projects => new(AllowedProjectReferences.Keys);

    public static TheoryData<string> InnerProjects => new("PaySync.Domain", "PaySync.Application");

    [Fact]
    public void Every_src_project_has_a_rule()
    {
        var onDisk = Directory.GetDirectories(Path.Combine(BackendRoot(), "src"))
            .Select(d => Path.GetFileName(d)!)
            .Order();

        Assert.Equal(AllowedProjectReferences.Keys.Order(), onDisk);
    }

    [Theory]
    [MemberData(nameof(Projects))]
    public void Project_references_match_the_allow_list_exactly(string project)
    {
        var references = Items(project, "ProjectReference")
            .Select(e => Path.GetFileNameWithoutExtension(((string)e.Attribute("Include")!).Replace('\\', '/')))
            .Order();

        Assert.Equal(AllowedProjectReferences[project].Order(), references);
    }

    // Domain and Application take no packages at all today. If Application ever needs one,
    // add an explicit per-project allow list here instead of loosening the check.
    [Theory]
    [MemberData(nameof(InnerProjects))]
    public void Inner_layers_have_no_package_or_framework_dependencies(string project)
    {
        var sdk = (string?)XDocument.Load(CsprojPath(project)).Root!.Attribute("Sdk");
        var found = PackageItems.SelectMany(name => Items(project, name)).Select(e => e.ToString());

        Assert.Equal("Microsoft.NET.Sdk", sdk);
        Assert.Empty(found);
        // An imported file could carry references this test never opens.
        Assert.Empty(Items(project, "Import"));
    }

    // Project file plus shared props/targets. Conditions are ignored on purpose: a conditional
    // reference still counts. Not evaluated: property expansion and files pulled in by Import
    // (which the check above rejects).
    private static IEnumerable<XElement> Items(string project, string name)
    {
        var root = BackendRoot();
        var files = new[]
        {
            CsprojPath(project),
            Path.Combine(root, "Directory.Build.props"),
            Path.Combine(root, "Directory.Build.targets"),
            Path.Combine(root, "Directory.Packages.props"),
            Path.Combine(root, "src", "Directory.Build.props"),
            Path.Combine(root, "src", "Directory.Build.targets"),
        };

        return files.Where(File.Exists).SelectMany(f => XDocument.Load(f).Descendants(name));
    }

    private static string CsprojPath(string project) =>
        Path.Combine(BackendRoot(), "src", project, project + ".csproj");

    private static string BackendRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PaySync.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("PaySync.sln not found above the test output.");
    }
}
