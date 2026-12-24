namespace SchoolManager.Structure.Tests;

/// <summary>Finds the files the rules are checked against.</summary>
internal static class Repository
{
    public static string Root { get; } = FindRoot();

    public static IReadOnlyList<string> SourceProjects() => Projects("src");

    public static IReadOnlyList<string> AllProjects() => [.. Projects("src"), .. Projects("tests")];

    public static IEnumerable<string> SourceFiles(params string[] extensions) => SourceFilesUnder(Root, extensions);

    public static IEnumerable<string> SourceFilesUnder(string root, params string[] extensions) =>
        Directory.EnumerateFiles(Path.Combine(root, "src"), "*", SearchOption.AllDirectories)
            .Where(file => extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            .Where(file => !IsBuildOutput(root, file));

    private static string[] Projects(string folder) =>
        Directory.GetFiles(Path.Combine(Root, folder), "*.csproj", SearchOption.AllDirectories);

    private static bool IsBuildOutput(string root, string file)
    {
        var parts = Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar);
        return parts.Contains("bin") || parts.Contains("obj");
    }

    private static string FindRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "SchoolManager.sln")))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException("SchoolManager.sln was not found above the test folder.");
    }
}
