namespace InitTool.Scan;

public sealed record ProjectScan(string Root, IReadOnlyList<string> Files);

public static class ProjectScanner
{
    public const int MaxFiles = 20_000;

    private static readonly HashSet<string> SkippedDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "node_modules", "vendor", "bin", "obj", ".tro-ly-ai-backup",
    };

    /// <summary>Liet ke file cua du an, duong dan tuong doi dung '/'; bo thu muc cam; toi da 20 000 file.</summary>
    public static ProjectScan Scan(string root)
    {
        var full = Path.GetFullPath(root);
        var files = new List<string>();
        Walk(full, full, files);
        files.Sort(StringComparer.Ordinal);
        return new ProjectScan(root, files);
    }

    private static void Walk(string root, string dir, List<string> files)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
        {
            if (files.Count >= MaxFiles) return;

            var name = Path.GetFileName(entry);
            if (Directory.Exists(entry))
            {
                if (!SkippedDirs.Contains(name)) Walk(root, entry, files);
            }
            else
            {
                files.Add(Path.GetRelativePath(root, entry).Replace('\\', '/'));
            }
        }
    }
}
