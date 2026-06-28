namespace DepScope.Scanner;

/// <summary>
/// Resolves the list of csproj files and their group labels from a solution or folder input.
/// </summary>
internal static class SolutionResolver
{
    private static readonly string[] ExcludedDirs = ["bin", "obj", ".git", ".vs", "node_modules"];

    /// <summary>
    /// Resolves csproj entries from a .sln file.
    /// Returns (absoluteCsprojPath, solutionFolder).
    /// </summary>
    public static List<(string AbsPath, string? Group)> ResolveFromSln(string slnPath)
    {
        var slnDir = Path.GetDirectoryName(Path.GetFullPath(slnPath)) ?? "";
        string text;
        try { text = File.ReadAllText(slnPath); }
        catch { return []; }

        var result = new List<(string, string?)>();
        foreach (var (relative, folder) in CsprojParser.ReadSlnProjects(text))
        {
            var abs = Path.GetFullPath(Path.Combine(slnDir, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (File.Exists(abs))
                result.Add((abs, folder));
        }
        return result;
    }

    /// <summary>
    /// Resolves csproj entries from a .slnx file.
    /// Returns (absoluteCsprojPath, solutionFolder).
    /// </summary>
    public static List<(string AbsPath, string? Group)> ResolveFromSlnx(string slnxPath)
    {
        var slnDir = Path.GetDirectoryName(Path.GetFullPath(slnxPath)) ?? "";
        string text;
        try { text = File.ReadAllText(slnxPath); }
        catch { return []; }

        var result = new List<(string, string?)>();
        foreach (var (relative, folder) in CsprojParser.ReadSlnxProjects(text))
        {
            var abs = Path.GetFullPath(Path.Combine(slnDir, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (File.Exists(abs))
                result.Add((abs, folder));
        }
        return result;
    }

    /// <summary>
    /// Resolves csproj entries by recursively walking a directory.
    /// Excludes bin/, obj/, .git/, .vs/, node_modules/ segments.
    /// Group = relative directory path from the root.
    /// </summary>
    public static List<(string AbsPath, string? Group)> ResolveFromFolder(string folderPath)
    {
        var root = Path.GetFullPath(folderPath);
        var result = new List<(string, string?)>();
        CollectCsproj(root, root, result);
        return result;
    }

    private static void CollectCsproj(string root, string current, List<(string, string?)> result)
    {
        try
        {
            foreach (var file in Directory.GetFiles(current, "*.csproj"))
            {
                var dir = Path.GetDirectoryName(file) ?? "";
                var rel = Path.GetRelativePath(root, dir);
                var group = rel == "." ? null : rel.Replace(Path.DirectorySeparatorChar, '/');
                result.Add((file, group));
            }

            foreach (var sub in Directory.GetDirectories(current))
            {
                var name = Path.GetFileName(sub);
                if (ExcludedDirs.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                CollectCsproj(root, sub, result);
            }
        }
        catch { /* skip inaccessible directories */ }
    }
}
