using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace SchoolManager.Structure.Tests;

/// <summary>TEST-001: only the approved SQLite parts, and every version in one file.</summary>
public sealed class PackageRulesTests
{
    // Exact names. A new SQLite package fails the build until the Senior Developer approves it.
    private static readonly HashSet<string> ApprovedSqlitePackages = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.Data.Sqlite.Core",
        "SQLite3MC.PCLRaw.bundle",
        "SQLite3MC.PCLRaw.lib",
        "SQLite3MC.PCLRaw.provider",
        "SQLitePCLRaw.core",
    };

    [Theory]
    [InlineData("SQLite3MC.PCLRaw.bundle", true)]
    [InlineData("SQLitePCLRaw.core", true)]
    [InlineData("Dapper", true)]
    [InlineData("Microsoft.Data.Sqlite", false)]
    [InlineData("SQLitePCLRaw.bundle_e_sqlite3", false)]
    [InlineData("SQLitePCLRaw.lib.e_sqlite3", false)]
    [InlineData("System.Data.SQLite", false)]
    [InlineData("sqlite-net-pcl", false)]
    [InlineData("SQLite3MC.Something.New", false)]
    [InlineData("Zetetic.SQLCipher", false)]
    public void Only_listed_SQLite_packages_pass(string package, bool accepted) =>
        Assert.Equal(accepted, !IsUnapproved(package));

    [Fact]
    public void Every_SQLite_package_is_on_the_approved_list()
    {
        var problems = new List<string>();

        foreach (var project in Repository.AllProjects())
        {
            var assets = Path.Combine(Path.GetDirectoryName(project)!, "obj", "project.assets.json");
            Assert.True(File.Exists(assets), $"Restore the whole solution first. Missing: {assets}");

            using var json = JsonDocument.Parse(File.ReadAllText(assets));
            problems.AddRange(json.RootElement.GetProperty("libraries")
                .EnumerateObject()
                .Select(library => library.Name.Split('/')[0])
                .Where(IsUnapproved)
                .Select(package => $"{Path.GetFileNameWithoutExtension(project)} brings in {package}"));
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void No_project_file_contains_a_package_version()
    {
        var problems = Repository.AllProjects()
            .Where(project => XDocument.Load(project)
                .Descendants("PackageReference")
                .Any(r => r.Attribute("Version") is not null
                    || r.Attribute("VersionOverride") is not null
                    || r.Element("Version") is not null
                    || r.Element("VersionOverride") is not null))
            .Select(project => Path.GetFileName(project))
            .ToArray();

        Assert.True(problems.Length == 0, "Versions belong in Directory.Packages.props: " + string.Join(", ", problems));
    }

    private static bool IsUnapproved(string package) =>
        (package.Contains("sqlite", StringComparison.OrdinalIgnoreCase)
            || package.Contains("sqlcipher", StringComparison.OrdinalIgnoreCase))
        && !ApprovedSqlitePackages.Contains(package);
}
