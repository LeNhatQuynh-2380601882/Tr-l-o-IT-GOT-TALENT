namespace InitTool.Scan;

public sealed record ProjectScan(string Root, IReadOnlyList<string> Files)
{
    /// <summary>True khi quet dung o gioi han MaxFiles (danh sach file khong day du).</summary>
    public bool Truncated { get; init; }
}

public static class ProjectScanner
{
    public const int MaxFiles = 20_000;

    private static readonly HashSet<string> SkippedDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "node_modules", "vendor", "bin", "obj", ".tro-ly-ai-backup",
        "venv", ".venv", "env", "__pycache__", ".vs", ".idea", "dist", "build",
    };

    private static readonly string[] SkippedRelativeDirs = { "wwwroot/lib" };

    /// <summary>
    /// Liet ke file cua du an (duong dan tuong doi dung '/'), theo chieu rong de file nong duoc lay truoc;
    /// bo thu muc cam va lien ket (junction/symlink); toi da 20 000 file.
    /// </summary>
    public static ProjectScan Scan(string root)
    {
        var full = Path.GetFullPath(root);
        var files = new List<string>();
        var truncated = false;
        var queue = new Queue<string>();
        queue.Enqueue(full);

        while (queue.Count > 0 && !truncated)
        {
            var dir = queue.Dequeue();
            IEnumerable<string> entries;
            try
            {
                entries = Directory.EnumerateFileSystemEntries(dir).OrderBy(e => e, StringComparer.Ordinal).ToList();
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            var subDirs = new List<string>();
            foreach (var entry in entries)
            {
                FileAttributes attrs;
                try { attrs = File.GetAttributes(entry); }
                catch (Exception e) when (e is UnauthorizedAccessException or IOException) { continue; }

                if ((attrs & FileAttributes.ReparsePoint) != 0) continue;

                var relative = Path.GetRelativePath(full, entry).Replace('\\', '/');
                if ((attrs & FileAttributes.Directory) != 0)
                {
                    if (!IsSkipped(Path.GetFileName(entry), relative)) subDirs.Add(entry);
                    continue;
                }

                if (files.Count >= MaxFiles) { truncated = true; break; }
                files.Add(relative);
            }

            foreach (var sub in subDirs) queue.Enqueue(sub);
        }

        files.Sort(StringComparer.Ordinal);
        return new ProjectScan(root, files) { Truncated = truncated };
    }

    private static bool IsSkipped(string name, string relative)
        => SkippedDirs.Contains(name)
           || SkippedRelativeDirs.Any(d => relative.Equals(d, StringComparison.OrdinalIgnoreCase));
}
