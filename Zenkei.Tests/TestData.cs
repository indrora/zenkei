namespace Zenkei.Tests;

/// <summary>Locates the repository's <c>testdata/</c> folder from the test binary.</summary>
internal static class TestData
{
    public static string RepoRoot { get; } = FindRepoRoot();

    /// <summary>Absolute path of a file under <c>testdata/</c>; fails loudly if it is missing.</summary>
    public static string File(string relativePath)
    {
        var path = Path.Combine(RepoRoot, "testdata", relativePath);
        if (!System.IO.File.Exists(path))
            throw new FileNotFoundException($"Test data file not found: {path}", path);
        return path;
    }

    /// <summary>A fresh, empty directory under the system temp folder for one test's output.</summary>
    public static string NewTempDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), "zenkei-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string FindRepoRoot()
    {
        // bin/<config>/<tfm>/ → walk up until the solution file appears.
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (System.IO.File.Exists(Path.Combine(dir.FullName, "Zenkei.slnx")))
                return dir.FullName;
        throw new DirectoryNotFoundException(
            $"Could not find Zenkei.slnx above {AppContext.BaseDirectory}.");
    }
}
