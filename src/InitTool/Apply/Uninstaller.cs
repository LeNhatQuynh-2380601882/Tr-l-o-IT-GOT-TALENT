using System.Text;
using System.Text.Json;
using InitTool.Env;
using InitTool.Io;

namespace InitTool.Apply;

/// <summary>
/// Go cai dat theo manifest: khoi phuc file da sua tu ban sao luu, xoa file da them, go dong .gitignore, don .env cua loi.
/// File da sua ma nguoi dung lai sua tiep sau khi cai thi khong ghi de tru khi ho go CO.
/// </summary>
public static class Uninstaller
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly byte[] Bom = { 0xEF, 0xBB, 0xBF };

    /// <returns>true khi da go (co the con file bi bo qua, da bao qua Warn); false khi khong co gi de go hoac nguoi dung khong go CO.</returns>
    public static bool Run(string root, EnvFile aiEnv, IConsoleIO io)
    {
        var rootFull = Installer.RootFull(root);
        var backupDir = Installer.FindExistingBackup(rootFull);
        if (backupDir is null)
        {
            io.Warn("Khong tim thay ban cai dat Tro ly AI nao (khong co manifest) trong thu muc nay.");
            return false;
        }

        Manifest m;
        string giPath;
        try
        {
            m = Manifest.FromJson(File.ReadAllText(Path.Combine(backupDir, Installer.ManifestName), Utf8NoBom));
            foreach (var rel in m.Modified.Concat(m.Added).Concat(m.AddedDirs)) Installer.ResolveSafe(rootFull, rel);
            giPath = Installer.ResolveSafe(rootFull, Installer.GitignoreName);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            io.Warn($"Manifest trong '{backupDir}' hong hoac tro ra ngoai website ({e.Message}); khong go tu dong.");
            return false;
        }

        io.Info($"Se go Tro ly AI (website '{m.SiteId}', cai luc {m.CreatedUtc}):");
        foreach (var rel in m.Modified) io.Info($"  khoi phuc: {rel}");
        foreach (var rel in m.Added) io.Info($"  xoa: {rel}");
        if (m.GitignoreAdded.Count > 0 || m.GitignoreCreated) io.Info("  go cac dong da them vao .gitignore");
        if (!io.ConfirmCo("Go cai dat? Go CO de dong y"))
        {
            io.Info("Khong thay doi gi.");
            return false;
        }

        var skipped = new List<string>(); // nguoi dung khong dong y ghi de / thieu ban sao luu
        var failed = new List<string>();  // loi IO: de ban chay lai sau khi xu ly
        foreach (var rel in m.Modified)
        {
            try
            {
                var full = Installer.ResolveSafe(rootFull, rel);
                var copy = Path.Combine(backupDir, Installer.FilesDirName, rel);
                if (!File.Exists(copy))
                {
                    io.Warn($"Thieu ban sao luu cua '{rel}'; bo qua file nay.");
                    skipped.Add(rel);
                    continue;
                }
                var backupBytes = File.ReadAllBytes(copy);
                if (File.Exists(full))
                {
                    var currentBytes = File.ReadAllBytes(full);
                    if (currentBytes.AsSpan().SequenceEqual(backupBytes)) continue; // da khoi phuc o lan chay truoc
                    var expected = m.ModifiedHashes.TryGetValue(rel, out var h) ? h : null;
                    if (expected is null || Installer.Hash(currentBytes) != expected)
                    {
                        io.Warn($"File '{rel}' da duoc sua sau khi cai dat.");
                        if (!io.ConfirmCo($"Ghi de '{rel}' bang ban goc (mat nhung thay doi sau khi cai)? Go CO de ghi de"))
                        {
                            skipped.Add(rel);
                            continue;
                        }
                    }
                }
                File.WriteAllBytes(full, backupBytes);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                io.Warn($"Khong khoi phuc duoc '{rel}': {e.Message}");
                failed.Add(rel);
            }
        }

        foreach (var rel in m.Added)
        {
            try
            {
                var full = Installer.ResolveSafe(rootFull, rel);
                if (!File.Exists(full)) continue;
                var expected = m.AddedHashes.TryGetValue(rel, out var h) ? h : null;
                if (expected is null || Installer.Hash(File.ReadAllBytes(full)) != expected)
                {
                    io.Warn($"File '{rel}' do init them vao nhung da duoc sua sau khi cai dat.");
                    if (!io.ConfirmCo($"Xoa '{rel}' (mat nhung thay doi cua ban)? Go CO de xoa"))
                    {
                        skipped.Add(rel);
                        continue;
                    }
                }
                File.Delete(full);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                io.Warn($"Khong xoa duoc '{rel}': {e.Message}");
                failed.Add(rel);
            }
        }
        foreach (var rel in m.AddedDirs.Reverse())
        {
            try
            {
                var dir = Installer.ResolveSafe(rootFull, rel);
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* thu muc con dung: de lai */ }
        }

        try { RestoreGitignore(m, backupDir, giPath, io); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            io.Warn($"Khong khoi phuc duoc .gitignore: {e.Message}");
            failed.Add(Installer.GitignoreName);
        }

        if (failed.Count > 0)
        {
            io.Warn($"Go chua xong ({failed.Count} loi: {string.Join(", ", failed)}). Hay xu ly roi chay lai go cai dat; manifest va ban sao luu van con o '{backupDir}'.");
            return false;
        }

        // Chi go origin do chinh init them; origin co tu truoc (web demo, website khac) phai giu.
        if (m.OriginAdded == true) aiEnv.RemoveFromList("ALLOWED_ORIGINS", m.Origin);
        else if (m.OriginAdded is null)
            io.Info($"Manifest cua ban init cu khong ghi origin '{m.Origin}' co phai do init them khong: giu nguyen trong ALLOWED_ORIGINS. "
                    + "Neu khong con dung, tu xoa no khoi ALLOWED_ORIGINS trong .env cua repo AI.");
        aiEnv.RemoveFromListByPrefix("JWT_SITE_KEYS", m.SiteId + ":");
        aiEnv.Save();

        var backupRoot = Path.GetDirectoryName(backupDir)!;
        if (skipped.Count == 0)
        {
            Directory.Delete(backupDir, true);
            if (!Directory.EnumerateFileSystemEntries(backupRoot).Any()) Directory.Delete(backupRoot);
            io.Info("Da go xong.");
        }
        else
        {
            // Giu ban goc cho nguoi dung tu khoi phuc, nhung bo manifest de khong chan cai lai.
            File.Move(Path.Combine(backupDir, Installer.ManifestName), Path.Combine(backupDir, "manifest.da-go.json"), true);
            io.Warn($"Da go, tru {skipped.Count} file bi bo qua: {string.Join(", ", skipped)}. Ban goc con o '{backupDir}'.");
        }
        return true;
    }

    private static void RestoreGitignore(Manifest m, string backupDir, string giPath, IConsoleIO io)
    {
        if (m.GitignoreHash is null || !File.Exists(giPath)) return;
        var current = File.ReadAllBytes(giPath);
        var origCopy = Path.Combine(backupDir, Installer.GitignoreOriginal);
        if (!m.GitignoreCreated && File.Exists(origCopy) && current.AsSpan().SequenceEqual(File.ReadAllBytes(origCopy))) return; // da khoi phuc
        if (Installer.Hash(current) == m.GitignoreHash)
        {
            // Nguyen trang nhu luc init ghi: tra ve dung ban goc (hoac xoa neu init tao moi).
            if (m.GitignoreCreated) File.Delete(giPath);
            else
            {
                var orig = Path.Combine(backupDir, Installer.GitignoreOriginal);
                if (File.Exists(orig)) File.Copy(orig, giPath, true);
                else RemoveLines(giPath, current, m.GitignoreAdded);
            }
            return;
        }

        // Nguoi dung da sua .gitignore: chi go dung cac dong init them.
        RemoveLines(giPath, current, m.GitignoreAdded);
        io.Info(".gitignore da duoc sua sau khi cai; chi go cac dong do init them.");
    }

    private static void RemoveLines(string giPath, byte[] current, IReadOnlyList<string> lines)
    {
        var hasBom = current.Length >= 3 && current.AsSpan(0, 3).SequenceEqual(Bom);
        var text = Utf8NoBom.GetString(current, hasBom ? 3 : 0, current.Length - (hasBom ? 3 : 0));
        var drop = lines.Select(l => l.Trim()).ToHashSet(StringComparer.Ordinal);
        var kept = new StringBuilder();
        var start = 0;
        while (start < text.Length)
        {
            var lf = text.IndexOf('\n', start);
            var end = lf < 0 ? text.Length : lf + 1;
            var line = text[start..end];
            if (!drop.Contains(line.Trim())) kept.Append(line);
            start = end;
        }
        var body = Utf8NoBom.GetBytes(kept.ToString());
        File.WriteAllBytes(giPath, hasBom ? Bom.Concat(body).ToArray() : body);
    }
}
