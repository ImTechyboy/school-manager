using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace SchoolManager.Structure.Tests;

/// <summary>TEST-002: project references follow the table in ARCHITECTURE.md section 3.</summary>
public sealed partial class ProjectRulesTests
{
    private static readonly Dictionary<string, string[]> AllowedReferences = new()
    {
        ["SchoolManager.Domain"] = [],
        ["SchoolManager.Application"] = ["SchoolManager.Domain"],
        ["SchoolManager.Data"] = ["SchoolManager.Application", "SchoolManager.Domain"],
        ["SchoolManager.Printing"] = ["SchoolManager.Application", "SchoolManager.Domain"],
        ["SchoolManager.Attendance.Contracts"] = [],
        ["SchoolManager.Attendance.Helper"] = ["SchoolManager.Attendance.Contracts"],
        ["SchoolManager.Attendance.T52"] = ["SchoolManager.Attendance.Contracts"],
        // Data, Printing and the T-52 reader are for joining the parts in App.xaml.cs only.
        ["SchoolManager.Desktop"] = ["SchoolManager.Application", "SchoolManager.Data", "SchoolManager.Printing", "SchoolManager.Attendance.T52"],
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

    [Fact]
    public void Only_App_xaml_cs_in_Desktop_uses_Data_or_Printing()
    {
        var problems = DataOrPrintingUses(Repository.Root);

        Assert.True(problems.Length == 0, string.Join(Environment.NewLine, problems));
    }

    [Theory]
    [InlineData("App.xaml.cs", "using SchoolManager.Data;", true)]
    [InlineData("Shell/ShellWindow.xaml.cs", "using SchoolManager.Data;", false)]
    [InlineData("Shell/ShellWindow.xaml.cs", "var x = new SchoolManager.Printing.Common.PrinterService();", false)]
    [InlineData("Shell/ShellWindow.xaml", "xmlns:p=\"clr-namespace:SchoolManager.Printing;assembly=SchoolManager.Printing\"", false)]
    [InlineData("Screens/App.xaml.cs", "using SchoolManager.Data;", false)]
    [InlineData("Screens/View.xaml.cs", "// SchoolManager.Data is joined in App.xaml.cs", true)]
    [InlineData("App.xaml.cs", "using SchoolManager.Attendance.T52;", true)]
    [InlineData("Screens/Page.cs", "using SchoolManager.Attendance.T52;", false)]
    [InlineData("Common/Link.cs", "var x = new SchoolManager.Attendance.Contracts.MachineRecord(default, \"\", \"\");", false)]
    [InlineData("SchoolManager.Desktop.csproj", "<Project><ItemGroup><Using Include=\"SchoolManager.Data\" /></ItemGroup></Project>", false)]
    [InlineData("SchoolManager.Desktop.csproj", "<Project><ItemGroup><Using Include=\"SchoolManager.Printing.Common\" /></ItemGroup></Project>", false)]
    [InlineData("SchoolManager.Desktop.csproj", "<Project><ItemGroup><ProjectReference Include=\"..\\SchoolManager.Data\\SchoolManager.Data.csproj\" /></ItemGroup></Project>", true)]
    public void Desktop_rule_allows_only_the_root_App_xaml_cs(string path, string line, bool accepted)
    {
        var root = Directory.CreateTempSubdirectory("desktop-rule-").FullName;

        try
        {
            var file = Path.Combine(root, "src", "SchoolManager.Desktop", path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, line);

            Assert.Equal(accepted, DataOrPrintingUses(root).Length == 0);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string[] DataOrPrintingUses(string root)
    {
        var desktop = Path.Combine(root, "src", "SchoolManager.Desktop");
        var joiningFile = Path.Combine(desktop, "App.xaml.cs");

        // A <Using> entry in the project file makes a namespace visible to every file.
        var globalUsings = Repository.SourceFilesUnder(root, ".csproj")
            .Where(file => file.StartsWith(desktop + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Where(file => XDocument.Load(file)
                .Descendants("Using")
                .Any(u => DataOrPrinting().IsMatch(u.Attribute("Include")?.Value ?? "")));

        var sourceUses = Repository.SourceFilesUnder(root, ".cs", ".xaml")
            .Where(file => file.StartsWith(desktop + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Where(file => file != joiningFile)
            .Where(file =>
            {
                var text = File.ReadAllText(file);
                return DataOrPrinting().IsMatch(file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                    ? CSharpText.WithoutComments(text)
                    : text);
            });

        return globalUsings.Concat(sourceUses)
            .Select(file => $"{Path.GetRelativePath(root, file)} must not use Data or Printing")
            .ToArray();
    }

    [GeneratedRegex(@"\bSchoolManager\s*\.\s*(?:Data|Printing|Attendance\s*\.\s*(?:T52|Contracts))\b")]
    private static partial Regex DataOrPrinting();
}
