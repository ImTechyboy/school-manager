using System.Xml.Linq;
using Xunit;

namespace SchoolManager.Structure.Tests;

/// <summary>TEST-002: project references follow the table in ARCHITECTURE.md section 3.</summary>
public sealed class ProjectRulesTests
{
    private static readonly Dictionary<string, string[]> AllowedReferences = new()
    {
        ["SchoolManager.Domain"] = [],
        ["SchoolManager.Application"] = ["SchoolManager.Domain"],
        ["SchoolManager.Data"] = ["SchoolManager.Application", "SchoolManager.Domain"],
        ["SchoolManager.Printing"] = ["SchoolManager.Application", "SchoolManager.Domain"],
        ["SchoolManager.Attendance.Contracts"] = [],
        ["SchoolManager.Attendance.Helper"] = ["SchoolManager.Attendance.Contracts"],
        // Data and Printing are for joining the parts in App.xaml.cs only.
        ["SchoolManager.Desktop"] = ["SchoolManager.Application", "SchoolManager.Data", "SchoolManager.Printing"],
    };

    [Fact]
    public void Source_folder_holds_exactly_the_approved_projects()
    {
        var found = Repository.SourceProjects().Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal);

        Assert.Equal(AllowedReferences.Keys.Order(StringComparer.Ordinal), found);
    }

    [Fact]
    public void Project_references_match_the_approved_table()
    {
        var problems = new List<string>();

        foreach (var project in Repository.SourceProjects())
        {
            var name = Path.GetFileNameWithoutExtension(project);
            var actual = XDocument.Load(project)
                .Descendants("ProjectReference")
                .Select(e => Path.GetFileNameWithoutExtension(e.Attribute("Include")!.Value.Replace('\\', '/')))
                .ToArray();
            var allowed = AllowedReferences.GetValueOrDefault(name, []);

            problems.AddRange(actual.Except(allowed).Select(r => $"{name} must not refer to {r}"));
            problems.AddRange(allowed.Except(actual).Select(r => $"{name} is missing its reference to {r}"));
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }
}
