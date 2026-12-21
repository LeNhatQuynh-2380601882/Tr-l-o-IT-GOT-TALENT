using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace InitTool.Apply;

/// <summary>
/// Ghi ChangeSet vao website: kiem tra tat ca truoc, sao luu ban goc, ghi, cap nhat .gitignore, cuoi cung moi viet manifest.
/// Loi giua chung thi khoi phuc het nhung gi da lam roi nem lai. Khong bao gio ghi de file khong ton tai luc lap ke hoach.
/// </summary>
public static class Installer
{
    public const string BackupDirName = ".tro-ly-ai-backup";
    public const string ManifestName = "manifest.json";
    internal const string FilesDirName = "files";
    internal const string GitignoreName = ".gitignore";
    internal const string GitignoreOriginal = "gitignore.orig";

    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly UTF8Encoding Utf8Strict = new(false, true);
    private static readonly byte[] Bom = { 0xEF, 0xBB, 0xBF };

    /// <summary>Thu muc sao luu moi nhat con manifest.json (website da cai), hoac null.</summary>
    public static string? FindExistingBackup(string root)
    {
        var dir = Path.Combine(Path.GetFullPath(root), BackupDirName);
        if (!Directory.Exists(dir)) return null;
        return Directory.EnumerateDirectories(dir)
            .Where(d => File.Exists(Path.Combine(d, ManifestName)))
            .OrderBy(d => Path.GetFileName(d), StringComparer.Ordinal)
            .LastOrDefault();
    }

    public static Manifest Apply(string root, Plan.ChangeSet cs, string siteId, string origin, bool originAdded = true)
    {
        ArgumentNullException.ThrowIfNull(cs);
        if (string.IsNullOrWhiteSpace(siteId)) throw new ArgumentException("Thieu ma website.", nameof(siteId));
        if (string.IsNullOrWhiteSpace(origin)) throw new ArgumentException("Thieu dia chi loi.", nameof(origin));
        var rootFull = RootFull(root);
        if (FindExistingBackup(rootFull) is { } existing)
            throw new InvalidOperationException($"Website nay da duoc cai Tro ly AI (xem '{existing}'). Hay go cai dat (go-cai-dat.bat) truoc khi cai lai.");

        // 1. Kiem tra het truoc khi dung den dia.
        var items = new List<Item>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in cs.Files)
        {
            var rel = NormalizeRel(f.RelPath);
            if (!seen.Add(rel)) throw new InvalidOperationException($"Duong dan '{rel}' xuat hien hai lan trong thay doi.");
            var full = ResolveSafe(rootFull, rel);

            if (f.OldContent is null)
            {
                if (File.Exists(full) || Directory.Exists(full))
                    throw new InvalidOperationException($"File '{rel}' vua xuat hien sau khi lap ke hoach; init khong ghi de file co san. Hay chay lai.");
                items.Add(new Item(rel, full, null, false, Utf8NoBom.GetBytes(f.NewContent)));
                continue;
            }

            if (!File.Exists(full))
                throw new InvalidOperationException($"File '{rel}' khong con ton tai; hay chay lai init.");
            var original = File.ReadAllBytes(full);
            var hasBom = original.Length >= 3 && original.AsSpan(0, 3).SequenceEqual(Bom);
            string current;
            try { current = Utf8Strict.GetString(original, hasBom ? 3 : 0, original.Length - (hasBom ? 3 : 0)); }
            catch (DecoderFallbackException) { throw new InvalidOperationException($"File '{rel}' khong phai UTF-8; init khong sua tu dong."); }
            if (!string.Equals(current, f.OldContent, StringComparison.Ordinal))
                throw new InvalidOperationException($"File '{rel}' da bi sua sau khi lap ke hoach (co the ban vua luu no). Khong ghi gi ca; hay chay lai init.");
            var body = Utf8NoBom.GetBytes(f.NewContent);
            items.Add(new Item(rel, full, original, hasBom, hasBom ? Bom.Concat(body).ToArray() : body));
        }

        var giPath = ResolveSafe(rootFull, GitignoreName);
        var backupRoot = ResolveSafe(rootFull, BackupDirName, allowReserved: true);
        var giOriginal = File.Exists(giPath) ? File.ReadAllBytes(giPath) : null;

        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var backupDir = Path.Combine(backupRoot, stamp);
        var undo = new List<Action>();
        Action? dropBackup = null; // chay sau cung, chi khi moi buoc khoi phuc khac thanh cong
        var addedDirs = new List<string>();
        try
        {
            // 2. Sao luu ban goc (chi file da co; file khoa/endpoint la file moi nen khong bao gio vao day).
            var backupRootExisted = Directory.Exists(backupRoot);
            Directory.CreateDirectory(backupDir);
            dropBackup = () =>
            {
                Directory.Delete(backupDir, true);
                if (!backupRootExisted && !Directory.EnumerateFileSystemEntries(backupRoot).Any()) Directory.Delete(backupRoot);
            };
            foreach (var it in items.Where(i => i.Original is not null))
            {
                var copy = Path.Combine(backupDir, FilesDirName, it.Rel);
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.WriteAllBytes(copy, it.Original!);
            }
            if (giOriginal is not null) File.WriteAllBytes(Path.Combine(backupDir, GitignoreOriginal), giOriginal);

            // 3. Ghi file.
            var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
            var addedHashes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var it in items)
            {
                if (it.Original is null)
                {
                    addedHashes[it.Rel] = Hash(it.Content);
                    EnsureParentDirs(rootFull, it.Rel, undo, addedDirs);
                    using var fs = new FileStream(it.Full, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    undo.Add(() => File.Delete(it.Full));
                    fs.Write(it.Content);
                }
                else
                {
                    using var fs = new FileStream(it.Full, FileMode.Truncate, FileAccess.Write, FileShare.None);
                    undo.Add(() => File.WriteAllBytes(it.Full, it.Original));
                    fs.Write(it.Content);
                    hashes[it.Rel] = Hash(it.Content);
                }
            }

            // 4. .gitignore
            var gitignoreAdded = new List<string>();
            string? giHash = null;
            var giCreated = giOriginal is null;
            var wanted = cs.GitignoreLines.Append(Plan.ChangePlanner.BackupIgnore)
                .Select(l => l?.Trim() ?? "").Where(l => l.Length > 0 && !l.Contains('\n') && !l.Contains('\r'))
                .Distinct(StringComparer.Ordinal).ToList();
            var (giContent, added) = BuildGitignore(giOriginal, wanted);
            if (giContent is not null)
            {
                gitignoreAdded.AddRange(added);
                undo.Add(() => { if (giOriginal is null) { if (File.Exists(giPath)) File.Delete(giPath); } else File.WriteAllBytes(giPath, giOriginal); });
                File.WriteAllBytes(giPath, giContent);
                giHash = Hash(giContent);
            }

            // 5. Manifest viet cuoi cung: co manifest nghia la da cai xong.
            var manifest = new Manifest(siteId.Trim(), origin.Trim(), stamp,
                items.Where(i => i.Original is not null).Select(i => i.Rel).ToList(),
                items.Where(i => i.Original is null).Select(i => i.Rel).ToList(),
                gitignoreAdded, giCreated && giContent is not null)
            {
                AddedDirs = addedDirs,
                ModifiedHashes = hashes,
                AddedHashes = addedHashes,
                GitignoreHash = giHash,
                OriginAdded = originAdded,
            };
            File.WriteAllText(Path.Combine(backupDir, ManifestName), manifest.ToJson(), Utf8NoBom);
            return manifest;
        }
        catch (Exception ex)
        {
            var problems = RunUndo(undo);
            if (problems.Count == 0 && dropBackup is not null)
            {
                try { dropBackup(); } catch (Exception e) { problems.Add(e.Message); }
            }
            if (problems.Count == 0) throw;
            throw new InvalidOperationException(
                $"Ghi that bai ({ex.Message}) va khong khoi phuc het duoc: {string.Join("; ", problems)}. Ban goc van con o '{backupDir}'.", ex);
        }
    }

    // ---------- tien ich dung chung voi Uninstaller ----------

    internal static string RootFull(string root)
        => Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    internal static string NormalizeRel(string raw, bool allowReserved = false)
    {
        var rel = (raw ?? "").Trim().Replace('\\', '/');
        if (rel.Length == 0 || rel.StartsWith('/') || rel.Contains(':') || Path.IsPathRooted(rel) || rel.Any(char.IsControl)
            || rel.Split('/').Any(s => s.Length == 0 || s == "." || s == ".."))
            throw new InvalidOperationException($"Duong dan '{raw}' khong hop le (phai la duong dan tuong doi nam trong thu muc website).");
        var top = rel.Split('/')[0];
        if (!allowReserved && (top.Equals(".git", StringComparison.OrdinalIgnoreCase) || top.Equals(BackupDirName, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Khong dung den '{rel}': thu muc nay do he thong quan ly.");
        return rel;
    }

    /// <summary>Duong dan day du, bao dam nam trong root va khong di qua symlink/junction nao.</summary>
    internal static string ResolveSafe(string rootFull, string rel, bool allowReserved = false)
    {
        rel = NormalizeRel(rel, allowReserved);
        var full = Path.GetFullPath(Path.Combine(rootFull, rel));
        if (!full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Duong dan '{rel}' nam ngoai thu muc website.");
        var cur = rootFull;
        foreach (var seg in rel.Split('/'))
        {
            cur = Path.Combine(cur, seg);
            FileAttributes attrs;
            try { attrs = File.GetAttributes(cur); }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { break; }
            if ((attrs & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException($"Duong dan '{rel}' di qua lien ket (symlink/junction) '{seg}'; tu choi vi co the tro ra ngoai website.");
        }
        return full;
    }

    internal static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    internal static List<string> RunUndo(List<Action> undo)
    {
        var problems = new List<string>();
        for (var i = undo.Count - 1; i >= 0; i--)
        {
            try { undo[i](); }
            catch (Exception e) { problems.Add(e.Message); }
        }
        return problems;
    }

    private static void EnsureParentDirs(string rootFull, string rel, List<Action> undo, List<string> addedDirs)
    {
        var segs = rel.Split('/');
        var cur = rootFull;
        for (var i = 0; i < segs.Length - 1; i++)
        {
            cur = Path.Combine(cur, segs[i]);
            if (Directory.Exists(cur)) continue;
            Directory.CreateDirectory(cur);
            var made = cur;
            undo.Add(() => { if (Directory.Exists(made) && !Directory.EnumerateFileSystemEntries(made).Any()) Directory.Delete(made); });
            addedDirs.Add(string.Join('/', segs.Take(i + 1)));
        }
    }

    /// <summary>Noi dung .gitignore moi (giu BOM, kieu xuong dong) va cac dong that su duoc them; null neu khong can ghi.</summary>
    private static (byte[]? Content, List<string> Added) BuildGitignore(byte[]? original, List<string> wanted)
    {
        var hasBom = original is { Length: >= 3 } && original.AsSpan(0, 3).SequenceEqual(Bom);
        var text = original is null ? "" : Utf8NoBom.GetString(original, hasBom ? 3 : 0, original.Length - (hasBom ? 3 : 0));
        var present = text.Split('\n').Select(l => l.Trim()).ToHashSet(StringComparer.Ordinal);
        var added = wanted.Where(l => !present.Contains(l)).ToList();
        if (added.Count == 0) return (null, added);

        var eol = text.Contains("\r\n") ? "\r\n" : "\n";
        var sb = new StringBuilder(text);
        if (text.Length > 0 && !text.EndsWith('\n')) sb.Append(eol);
        foreach (var l in added) sb.Append(l).Append(eol);
        var body = Utf8NoBom.GetBytes(sb.ToString());
        return (hasBom ? Bom.Concat(body).ToArray() : body, added);
    }

    private sealed record Item(string Rel, string Full, byte[]? Original, bool HadBom, byte[] Content);
}
