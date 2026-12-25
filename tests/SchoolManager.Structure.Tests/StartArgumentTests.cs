using Xunit;

namespace SchoolManager.Structure.Tests;

/// <summary>TEST-225 (DEC-42): nothing typed after the program's name can skip the login or choose a role.</summary>
public sealed class StartArgumentTests
{
    [Fact]
    public void The_app_reads_nothing_typed_after_its_name()
    {
        var uses = Repository.SourceFilesUnder(Repository.Root, ".cs")
            .Where(file => file.Contains($"src{Path.DirectorySeparatorChar}SchoolManager.Desktop", StringComparison.Ordinal))
            .Where(file =>
            {
                var code = CSharpText.CodeOnly(File.ReadAllText(file));
                return code.Contains(".Args", StringComparison.Ordinal)
                    || code.Contains("GetCommandLineArgs", StringComparison.Ordinal)
                    || code.Contains("Environment.CommandLine", StringComparison.Ordinal);
            })
            .ToArray();

        Assert.Empty(uses);
    }
}
