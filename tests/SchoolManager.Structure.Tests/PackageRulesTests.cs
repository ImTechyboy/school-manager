using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace SchoolManager.Structure.Tests;

/// <summary>TEST-001: only the approved SQLite parts, and every version in one file.</summary>
public sealed class PackageRulesTests
{
    [Fact]
    public void No_forbidden_SQLite_package_is_present_even_indirectly()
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
                .Where(IsForbidden)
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

    private static bool IsForbidden(string package) =>
        package.Equals("Microsoft.Data.Sqlite", StringComparison.OrdinalIgnoreCase)
        || package.StartsWith("SQLitePCLRaw.bundle_", StringComparison.OrdinalIgnoreCase)
        || package.StartsWith("SQLitePCLRaw.lib.", StringComparison.OrdinalIgnoreCase);
}
