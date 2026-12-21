using System.Diagnostics;
using System.Text;
using InitTool.Apply;
using InitTool.Env;
using InitTool.Io;
using InitTool.Plan;

namespace InitTool.Tests;

public sealed class InstallerTests : IDisposable
{
    private const string Origin = "http://localhost:8080";
    private const string SiteId = "is014";
    private readonly List<string> _parents = new();

    public void Dispose()
    {
        foreach (var p in _parents)
        {
            try { Directory.Delete(p, true); } catch { /* don't care */ }
        }
    }

    /// <summary>Website tam: thu muc con ten tuy chon (co dau/cach), co layout.html, tuy chon .gitignore, tuy chon git.</summary>
    private DirectoryInfo Project(string name = "site", bool git = false, string? gitignore = null, byte[]? layoutBytes = null)
    {
        var parent = Path.Combine(Path.GetTempPath(), "init-t9-" + Guid.NewGuid().ToString("N"));
        _parents.Add(parent);
        var dir = Directory.CreateDirectory(Path.Combine(parent, name));
        File.WriteAllBytes(Path.Combine(dir.FullName, "layout.html"),
            layoutBytes ?? new UTF8Encoding(false).GetBytes(PlanTestData.Layout));
        if (gitignore is not null) File.WriteAllBytes(Path.Combine(dir.FullName, ".gitignore"), new UTF8Encoding(false).GetBytes(gitignore));
        if (git)
        {
            PlanTestData.Run("git", "init -q", dir.FullName);
            PlanTestData.Run("git", "config user.email t@t.t", dir.FullName);
            PlanTestData.Run("git", "config user.name tester", dir.FullName);
            PlanTestData.Run("git", "config core.autocrlf false", dir.FullName);
            PlanTestData.Run("git", "add -A", dir.FullName);
            PlanTestData.Run("git", "commit -q -m init", dir.FullName);
        }
        return dir;
    }

    private static ChangeSet Plan(DirectoryInfo root)
        => PlanTestData.PlanOf(root, PlanTestData.Answers(PlanTestData.Detection("php")));

    private static string GitStatus(DirectoryInfo root) => PlanTestData.Run("git", "status --porcelain", root.FullName).Trim();

    private static EnvFile NewEnv(DirectoryInfo scratch, string content = "")
    {
        var path = Path.Combine(scratch.FullName, ".env");
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return EnvFile.Load(path);
    }

    private static string AllBytesAsText(string dir)
    {
        var sb = new StringBuilder();
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            sb.Append(Encoding.Latin1.GetString(File.ReadAllBytes(f))).Append('\n').Append(f).Append('\n');
        return sb.ToString();
    }

    // ---------- khoi phuc sach ----------

    [RuntimeFact("git")]
    public void Apply_then_uninstall_leaves_git_status_clean()
    {
        var root = Project(git: true, gitignore: "bin/\n");
        var env = NewEnv(root.Parent!);
        var cs = Plan(root);

        var m = Installer.Apply(root.FullName, cs, SiteId, Origin);

        Assert.NotEqual("", GitStatus(root));
        Assert.True(File.Exists(Path.Combine(root.FullName, "api", "ai-token.php")));
        Assert.Contains("<script", File.ReadAllText(Path.Combine(root.FullName, "layout.html")));
        Assert.Contains(".tro-ly-ai-backup/", m.GitignoreAdded);
        Assert.Contains("ai-tro-ly.config.php", m.GitignoreAdded);

        Assert.True(Uninstaller.Run(root.FullName, env, new ScriptedConsoleIO(true)));

        Assert.Equal("", GitStatus(root));
        Assert.False(Directory.Exists(Path.Combine(root.FullName, ".tro-ly-ai-backup")));
        Assert.False(Directory.Exists(Path.Combine(root.FullName, "api")));
    }

    [RuntimeFact("git")]
    public void Apply_then_uninstall_without_gitignore_removes_created_gitignore()
    {
        var root = Project(git: true);
        var env = NewEnv(root.Parent!);
        var m = Installer.Apply(root.FullName, Plan(root), SiteId, Origin);
        Assert.True(m.GitignoreCreated);
        Assert.True(File.Exists(Path.Combine(root.FullName, ".gitignore")));

        Assert.True(Uninstaller.Run(root.FullName, env, new ScriptedConsoleIO(true)));

        Assert.False(File.Exists(Path.Combine(root.FullName, ".gitignore")));
        Assert.Equal("", GitStatus(root));
    }

    [RuntimeFact("git")]
    public void Apply_and_uninstall_work_in_path_with_spaces_and_diacritics()
    {
        var root = Project("Dự án Thử", git: true, gitignore: "bin/\n");
        var env = NewEnv(root.Parent!);

        Installer.Apply(root.FullName, Plan(root), SiteId, Origin);
        Assert.NotEqual("", GitStatus(root));
        Assert.NotNull(Installer.FindExistingBackup(root.FullName));

        Assert.True(Uninstaller.Run(root.FullName, env, new ScriptedConsoleIO(true)));
        Assert.Equal("", GitStatus(root));
    }

    [Fact]
    public void Gitignore_without_trailing_newline_is_restored_byte_for_byte()
    {
        var root = Project(gitignore: "bin/");
        var before = File.ReadAllBytes(Path.Combine(root.FullName, ".gitignore"));
        var env = NewEnv(root.Parent!);

        Installer.Apply(root.FullName, Plan(root), SiteId, Origin);
        Assert.Contains(".tro-ly-ai-backup/", File.ReadAllText(Path.Combine(root.FullName, ".gitignore")));

        Assert.True(Uninstaller.Run(root.FullName, env, new ScriptedConsoleIO(true)));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(root.FullName, ".gitignore")));
    }

    [Fact]
    public void Apply_preserves_bom_and_crlf_and_uninstall_restores_exact_bytes()
    {
        var original = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(new UTF8Encoding(false).GetBytes("<html><body>\r\n<p>Xin chào</p>\r\n</body></html>\r\n")).ToArray();
        var root = Project(layoutBytes: original);
        var env = NewEnv(root.Parent!);
        var layout = Path.Combine(root.FullName, "layout.html");

        Installer.Apply(root.FullName, Plan(root), SiteId, Origin);

        var written = File.ReadAllBytes(layout);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, written.Take(3).ToArray());
        Assert.NotEqual((byte)0xEF, written[3]);
        var text = new UTF8Encoding(false).GetString(written, 3, written.Length - 3);
        Assert.Contains("<script", text);
        Assert.Contains("Xin chào", text);
        Assert.DoesNotContain("\r\r", text);

        Assert.True(Uninstaller.Run(root.FullName, env, new ScriptedConsoleIO(true)));
        Assert.Equal(original, File.ReadAllBytes(layout));
    }

    // ---------- manifest / cai lan 2 ----------

    [Fact]
    public void Second_install_is_refused_while_manifest_exists()
    {
        var root = Project();
        Assert.Null(Installer.FindExistingBackup(root.FullName));

        var m = Installer.Apply(root.FullName, Plan(root), SiteId, Origin);

        var found = Installer.FindExistingBackup(root.FullName);
        Assert.NotNull(found);
        Assert.Equal(m.CreatedUtc, Path.GetFileName(found));
        Assert.Matches(@"^\d{8}-\d{6}$", m.CreatedUtc);
        Assert.True(File.Exists(Path.Combine(found!, "manifest.json")));

        var cs2 = new ChangeSet(new[] { new FileChange("other.txt", null, "x", false) }, Array.Empty<string>(), "k");
        var ex = Assert.Throws<InvalidOperationException>(() => Installer.Apply(root.FullName, cs2, SiteId, Origin));
        Assert.Contains("go", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(Path.Combine(root.FullName, "other.txt")));
    }

    [Fact]
    public void Manifest_records_what_was_done()
    {
        var root = Project();
        var m = Installer.Apply(root.FullName, Plan(root), SiteId, Origin);

        Assert.Equal(SiteId, m.SiteId);
        Assert.Equal(Origin, m.Origin);
        Assert.Equal(new[] { "layout.html" }, m.Modified);
        Assert.Contains("api/ai-token.php", m.Added);
        Assert.Contains("ai-tro-ly.config.php", m.Added);
        Assert.Contains("api", m.AddedDirs);
    }

    // ---------- bao mat khoa ----------

    [Fact]
    public void Backup_dir_and_manifest_never_contain_site_key()
    {
        var root = Project(gitignore: "bin/\n");
        var cs = Plan(root);
        Installer.Apply(root.FullName, cs, SiteId, Origin);

        Assert.False(string.IsNullOrEmpty(cs.SiteKey));
        var all = AllBytesAsText(Path.Combine(root.FullName, ".tro-ly-ai-backup"));
        Assert.DoesNotContain(cs.SiteKey, all);
        // khoa co that trong file khoa (de chac test co y nghia)
        Assert.Contains(cs.SiteKey, File.ReadAllText(Path.Combine(root.FullName, "ai-tro-ly.config.php")));
    }

    // ---------- loi giua chung ----------

    [Fact]
    public void Failed_write_rolls_back()
    {
        var root = Project(gitignore: "bin/\n");
        var layout = Path.Combine(root.FullName, "layout.html");
        var before = File.ReadAllBytes(layout);
        var giBefore = File.ReadAllBytes(Path.Combine(root.FullName, ".gitignore"));
        var cs = Plan(root);
        // Doc duoc (de qua buoc kiem tra) nhung khong ghi duoc: loi xay ra SAU khi file endpoint va file khoa da ghi.
        using var hold = new FileStream(layout, FileMode.Open, FileAccess.Read, FileShare.Read);

        Assert.ThrowsAny<IOException>(() => Installer.Apply(root.FullName, cs, SiteId, Origin));
        hold.Dispose();

        Assert.Equal(before, File.ReadAllBytes(layout));
        Assert.False(File.Exists(Path.Combine(root.FullName, "api", "ai-token.php")));
        Assert.False(Directory.Exists(Path.Combine(root.FullName, "api")));
        Assert.False(File.Exists(Path.Combine(root.FullName, "ai-tro-ly.config.php")));
        Assert.False(Directory.Exists(Path.Combine(root.FullName, ".tro-ly-ai-backup")));
        Assert.Equal(giBefore, File.ReadAllBytes(Path.Combine(root.FullName, ".gitignore")));
        Assert.Null(Installer.FindExistingBackup(root.FullName));
    }

    [Fact]
    public void Failed_write_after_gitignore_created_removes_it()
    {
        var root = Project();
        var layout = Path.Combine(root.FullName, "layout.html");
        var cs = Plan(root);
        using var hold = new FileStream(layout, FileMode.Open, FileAccess.Read, FileShare.Read);

        Assert.ThrowsAny<IOException>(() => Installer.Apply(root.FullName, cs, SiteId, Origin));
        hold.Dispose();

        Assert.False(File.Exists(Path.Combine(root.FullName, ".gitignore")));
        Assert.Equal(new[] { "layout.html" }, Directory.EnumerateFileSystemEntries(root.FullName).Select(Path.GetFileName).ToArray());
    }

    [Fact]
    public void Locked_file_that_cannot_be_read_aborts_before_writing_anything()
    {
        var root = Project();
        var cs = Plan(root);
        using var hold = new FileStream(Path.Combine(root.FullName, "layout.html"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.ThrowsAny<IOException>(() => Installer.Apply(root.FullName, cs, SiteId, Origin));

        Assert.False(File.Exists(Path.Combine(root.FullName, "ai-tro-ly.config.php")));
        Assert.False(Directory.Exists(Path.Combine(root.FullName, ".tro-ly-ai-backup")));
    }

    // ---------- khong de len file ----------

    [Fact]
    public void Apply_refuses_to_overwrite_file_created_after_planning()
    {
        var root = Project();
        var cs = Plan(root);
        Directory.CreateDirectory(Path.Combine(root.FullName, "api"));
        File.WriteAllText(Path.Combine(root.FullName, "api", "ai-token.php"), "cua nguoi dung");

        var ex = Assert.Throws<InvalidOperationException>(() => Installer.Apply(root.FullName, cs, SiteId, Origin));

        Assert.Contains("ai-token.php", ex.Message);
        Assert.Equal("cua nguoi dung", File.ReadAllText(Path.Combine(root.FullName, "api", "ai-token.php")));
        Assert.False(File.Exists(Path.Combine(root.FullName, "ai-tro-ly.config.php")));
        Assert.False(Directory.Exists(Path.Combine(root.FullName, ".tro-ly-ai-backup")));
    }

    [Fact]
    public void Apply_aborts_when_modified_file_was_edited_after_planning()
    {
        var root = Project();
        var cs = Plan(root);
        var layout = Path.Combine(root.FullName, "layout.html");
        File.WriteAllText(layout, "<html><body>nguoi dung vua sua</body></html>");

        var ex = Assert.Throws<InvalidOperationException>(() => Installer.Apply(root.FullName, cs, SiteId, Origin));

        Assert.Contains("layout.html", ex.Message);
        Assert.Equal("<html><body>nguoi dung vua sua</body></html>", File.ReadAllText(layout));
        Assert.False(File.Exists(Path.Combine(root.FullName, "ai-tro-ly.config.php")));
        Assert.False(Directory.Exists(Path.Combine(root.FullName, ".tro-ly-ai-backup")));
    }

    // ---------- an toan duong dan ----------

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("a/../../evil.txt")]
    [InlineData("a/./b.txt")]
    [InlineData("C:/evil.txt")]
    [InlineData("/evil.txt")]
    [InlineData("\\\\server\\share\\evil.txt")]
    [InlineData("")]
    [InlineData(".git/hooks/pre-commit")]
    [InlineData(".tro-ly-ai-backup/x.txt")]
    public void Unsafe_relative_paths_are_rejected(string rel)
    {
        var root = Project();
        var cs = new ChangeSet(new[] { new FileChange(rel, null, "x", false) }, Array.Empty<string>(), "k");

        Assert.ThrowsAny<Exception>(() => Installer.Apply(root.FullName, cs, SiteId, Origin));

        Assert.False(File.Exists(Path.Combine(root.Parent!.FullName, "evil.txt")));
        Assert.Null(Installer.FindExistingBackup(root.FullName));
    }

    [Fact]
    public void Junction_escaping_the_root_is_rejected()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Project();
        var outside = Directory.CreateDirectory(Path.Combine(root.Parent!.FullName, "ben ngoai"));
        var link = Path.Combine(root.FullName, "lien-ket");
        try { PlanTestData.Run("cmd", $"/c mklink /J \"{link}\" \"{outside.FullName}\"", root.FullName); }
        catch { return; } // khong tao duoc junction tren may nay
        var cs = new ChangeSet(new[] { new FileChange("lien-ket/evil.txt", null, "x", false) }, Array.Empty<string>(), "k");

        Assert.ThrowsAny<Exception>(() => Installer.Apply(root.FullName, cs, SiteId, Origin));

        Assert.Empty(outside.GetFiles());
        Directory.Delete(link); // go lien ket truoc de khong xoa nham thu muc dich
    }

    // ---------- go cai dat ----------

    [Fact]
    public void Uninstall_removes_origin_and_site_key_from_env()
    {
        var root = Project();
        Installer.Apply(root.FullName, Plan(root), SiteId, "http://site");
        var env = NewEnv(root.Parent!, "ALLOWED_ORIGINS=http://localhost:5090,http://site\r\nJWT_SITE_KEYS=a:k1,is014:k2\r\nGEMINI_API_KEY=abc\r\n");

        Assert.True(Uninstaller.Run(root.FullName, env, new ScriptedConsoleIO(true)));

        var reloaded = EnvFile.Load(Path.Combine(root.Parent!.FullName, ".env"));
        Assert.Equal("http://localhost:5090", reloaded.Get("ALLOWED_ORIGINS"));
        Assert.Equal("a:k1", reloaded.Get("JWT_SITE_KEYS"));
        Assert.Equal("abc", reloaded.Get("GEMINI_API_KEY"));
    }

    [Fact]
    public void Manifest_records_whether_init_added_origin()
    {
        var a = Project();
        Assert.True(Installer.Apply(a.FullName, Plan(a), SiteId, "http://site", originAdded: true).OriginAdded);
        var b = Project();
        Assert.False(Installer.Apply(b.FullName, Plan(b), SiteId, "http://site", originAdded: false).OriginAdded);
        var json = File.ReadAllText(Path.Combine(Installer.FindExistingBackup(b.FullName)!, Installer.ManifestName));
        Assert.False(Manifest.FromJson(json).OriginAdded);
    }

    [Fact]
    public void Uninstall_keeps_origin_that_existed_before_install()
    {
        var root = Project();
        Installer.Apply(root.FullName, Plan(root), SiteId, "http://site", originAdded: false);
        var env = NewEnv(root.Parent!, "ALLOWED_ORIGINS=http://localhost:5090,http://site\r\nJWT_SITE_KEYS=a:k1,is014:k2\r\n");

        Assert.True(Uninstaller.Run(root.FullName, env, new ScriptedConsoleIO(true)));

        var reloaded = EnvFile.Load(Path.Combine(root.Parent!.FullName, ".env"));
        Assert.Equal("http://localhost:5090,http://site", reloaded.Get("ALLOWED_ORIGINS"));
        Assert.Equal("a:k1", reloaded.Get("JWT_SITE_KEYS"));
    }

    [Fact]
    public void Uninstall_old_manifest_without_origin_flag_keeps_origin_and_says_so()
    {
        var root = Project();
        Installer.Apply(root.FullName, Plan(root), SiteId, "http://site");
        // manifest cua ban init cu: khong co truong originAdded
        var path = Path.Combine(Installer.FindExistingBackup(root.FullName)!, Installer.ManifestName);
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Assert.True(node.Remove("originAdded"));
        File.WriteAllText(path, node.ToJsonString());
        var env = NewEnv(root.Parent!, "ALLOWED_ORIGINS=http://localhost:5090,http://site\r\nJWT_SITE_KEYS=a:k1,is014:k2\r\n");
        var io = new ScriptedConsoleIO(true);

        Assert.True(Uninstaller.Run(root.FullName, env, io));

        var reloaded = EnvFile.Load(Path.Combine(root.Parent!.FullName, ".env"));
        Assert.Equal("http://localhost:5090,http://site", reloaded.Get("ALLOWED_ORIGINS"));
        Assert.Equal("a:k1", reloaded.Get("JWT_SITE_KEYS"));
        Assert.Contains(io.Output, l => l.Contains("http://site") && l.Contains("ALLOWED_ORIGINS"));
    }

    [Fact]
    public void Uninstall_without_co_changes_nothing()
    {
        var root = Project(gitignore: "bin/\n");
        var cs = Plan(root);
        Installer.Apply(root.FullName, cs, SiteId, "http://site");
        var envText = "ALLOWED_ORIGINS=http://localhost:5090,http://site\nJWT_SITE_KEYS=a:k1,is014:k2\n";
        var env = NewEnv(root.Parent!, envText);
        var layout = Path.Combine(root.FullName, "layout.html");
        var layoutAfter = File.ReadAllBytes(layout);
        var io = new ScriptedConsoleIO(false);

        Assert.False(Uninstaller.Run(root.FullName, env, io));

        Assert.Equal(1, io.ConfirmCalls);
        Assert.Equal(layoutAfter, File.ReadAllBytes(layout));
        Assert.True(File.Exists(Path.Combine(root.FullName, "ai-tro-ly.config.php")));
        Assert.NotNull(Installer.FindExistingBackup(root.FullName));
        Assert.Equal(envText, File.ReadAllText(Path.Combine(root.Parent!.FullName, ".env")));
    }

    [Fact]
    public void Uninstall_without_manifest_returns_false()
    {
        var root = Project();
        var io = new ScriptedConsoleIO(true);

        Assert.False(Uninstaller.Run(root.FullName, NewEnv(root.Parent!), io));

        Assert.Equal(0, io.ConfirmCalls);
        Assert.NotEmpty(io.Warnings);
    }

    [Fact]
    public void Uninstall_skips_file_edited_after_install_unless_user_confirms()
    {
        var root = Project();
        Installer.Apply(root.FullName, Plan(root), SiteId, Origin);
        var layout = Path.Combine(root.FullName, "layout.html");
        File.AppendAllText(layout, "<!-- nguoi dung them -->\n");
        var edited = File.ReadAllBytes(layout);
        var io = new SequencedConsoleIO(true, false); // CO go cai dat, khong cho ghi de layout

        Assert.True(Uninstaller.Run(root.FullName, NewEnv(root.Parent!), io));

        Assert.Equal(edited, File.ReadAllBytes(layout));
        Assert.Contains(io.Warnings, w => w.Contains("layout.html"));
        Assert.False(File.Exists(Path.Combine(root.FullName, "ai-tro-ly.config.php")));
        // ban sao luu goc con de nguoi dung tu khoi phuc, nhung khong chan cai lai
        Assert.Null(Installer.FindExistingBackup(root.FullName));
        Assert.True(File.Exists(Directory.EnumerateFiles(Path.Combine(root.FullName, ".tro-ly-ai-backup"), "layout.html", SearchOption.AllDirectories).Single()));
    }

    [Fact]
    public void Uninstall_overwrites_edited_file_when_user_confirms()
    {
        var root = Project();
        var original = File.ReadAllBytes(Path.Combine(root.FullName, "layout.html"));
        Installer.Apply(root.FullName, Plan(root), SiteId, Origin);
        var layout = Path.Combine(root.FullName, "layout.html");
        File.AppendAllText(layout, "<!-- nguoi dung them -->\n");

        Assert.True(Uninstaller.Run(root.FullName, NewEnv(root.Parent!), new SequencedConsoleIO(true, true)));

        Assert.Equal(original, File.ReadAllBytes(layout));
        Assert.False(Directory.Exists(Path.Combine(root.FullName, ".tro-ly-ai-backup")));
    }

    // ---------- vong sua 1 ----------

    [Fact]
    public void Failed_rollback_keeps_backup_and_message_names_it()
    {
        var root = Project(gitignore: "bin/\n");
        var cs = Plan(root);
        var gi = Path.Combine(root.FullName, ".gitignore");
        // .gitignore doc duoc nhung khong ghi duoc: ghi that bai, va khoi phuc .gitignore cung that bai.
        using var hold = new FileStream(gi, FileMode.Open, FileAccess.Read, FileShare.Read);

        var ex = Assert.Throws<InvalidOperationException>(() => Installer.Apply(root.FullName, cs, SiteId, Origin));

        var backupRoot = Path.Combine(root.FullName, ".tro-ly-ai-backup");
        Assert.True(Directory.Exists(backupRoot));
        var stampDir = Directory.GetDirectories(backupRoot).Single();
        Assert.Contains(stampDir, ex.Message);
        Assert.True(File.Exists(Path.Combine(stampDir, "gitignore.orig")));
    }

    [Fact]
    public void Uninstall_asks_before_deleting_added_file_changed_after_install()
    {
        var root = Project();
        Installer.Apply(root.FullName, Plan(root), SiteId, Origin);
        var endpoint = Path.Combine(root.FullName, "api", "ai-token.php");
        File.AppendAllText(endpoint, "// nguoi dung sua\n");

        var io = new SequencedConsoleIO(true, false);
        Assert.True(Uninstaller.Run(root.FullName, NewEnv(root.Parent!), io));
        Assert.True(File.Exists(endpoint));
        Assert.Contains(io.Warnings, w => w.Contains("ai-token.php"));
        Assert.False(File.Exists(Path.Combine(root.FullName, "ai-tro-ly.config.php")));
    }

    [Fact]
    public void Uninstall_deletes_edited_added_file_when_user_confirms()
    {
        var root = Project();
        Installer.Apply(root.FullName, Plan(root), SiteId, Origin);
        var endpoint = Path.Combine(root.FullName, "api", "ai-token.php");
        File.AppendAllText(endpoint, "// nguoi dung sua\n");

        Assert.True(Uninstaller.Run(root.FullName, NewEnv(root.Parent!), new SequencedConsoleIO(true, true)));
        Assert.False(File.Exists(endpoint));
        Assert.False(Directory.Exists(Path.Combine(root.FullName, "api")));
    }

    [Fact]
    public void Tampered_manifest_listing_git_config_is_refused_at_uninstall()
    {
        var root = Project();
        Installer.Apply(root.FullName, Plan(root), SiteId, Origin);
        Directory.CreateDirectory(Path.Combine(root.FullName, ".git"));
        var gitConfig = Path.Combine(root.FullName, ".git", "config");
        File.WriteAllText(gitConfig, "[core]");
        var manifest = Path.Combine(Installer.FindExistingBackup(root.FullName)!, "manifest.json");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("api/ai-token.php", ".git/config"));
        var layoutAfter = File.ReadAllBytes(Path.Combine(root.FullName, "layout.html"));
        var io = new ScriptedConsoleIO(true);

        Assert.False(Uninstaller.Run(root.FullName, NewEnv(root.Parent!), io));

        Assert.Equal("[core]", File.ReadAllText(gitConfig));
        Assert.Equal(layoutAfter, File.ReadAllBytes(Path.Combine(root.FullName, "layout.html")));
        Assert.NotEmpty(io.Warnings);
    }

    [Fact]
    public void Uninstall_can_be_rerun_after_partial_failure()
    {
        var root = Project();
        var original = File.ReadAllBytes(Path.Combine(root.FullName, "layout.html"));
        Installer.Apply(root.FullName, Plan(root), SiteId, "http://site");
        var envPath = Path.Combine(root.Parent!.FullName, ".env");
        var envText = "ALLOWED_ORIGINS=http://localhost:5090,http://site\nJWT_SITE_KEYS=a:k1,is014:k2\n";
        var keyFile = Path.Combine(root.FullName, "ai-tro-ly.config.php");

        var io1 = new ScriptedConsoleIO(true);
        using (new FileStream(keyFile, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(Uninstaller.Run(root.FullName, NewEnv(root.Parent!, envText), io1));
        Assert.NotEmpty(io1.Warnings);
        Assert.Equal(envText, File.ReadAllText(envPath)); // loi giua chung: chua don .env
        Assert.NotNull(Installer.FindExistingBackup(root.FullName)); // con manifest de chay lai

        var io2 = new ScriptedConsoleIO(true);
        Assert.True(Uninstaller.Run(root.FullName, EnvFile.Load(envPath), io2));

        Assert.Empty(io2.Warnings); // layout da khoi phuc o lan 1: khong canh bao
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(root.FullName, "layout.html")));
        Assert.False(File.Exists(keyFile));
        Assert.False(Directory.Exists(Path.Combine(root.FullName, ".tro-ly-ai-backup")));
        Assert.Equal("ALLOWED_ORIGINS=http://localhost:5090\nJWT_SITE_KEYS=a:k1\n", File.ReadAllText(envPath));
    }

    [Fact]
    public void Manifest_missing_lists_is_treated_as_invalid_not_a_crash()
    {
        var root = Project();
        Installer.Apply(root.FullName, Plan(root), SiteId, Origin);
        var manifest = Path.Combine(Installer.FindExistingBackup(root.FullName)!, "manifest.json");
        File.WriteAllText(manifest, "{\"siteId\":\"is014\",\"origin\":\"http://x\",\"createdUtc\":\"20260101-000000\"}");
        var io = new ScriptedConsoleIO(true);

        Assert.False(Uninstaller.Run(root.FullName, NewEnv(root.Parent!), io));

        Assert.Contains(io.Warnings, w => w.Contains("Manifest"));
        Assert.Equal(0, io.ConfirmCalls);
    }

    /// <summary>Tra loi CO/khong theo thu tu tung lan hoi; het kich ban thi khong.</summary>
    private sealed class SequencedConsoleIO(params bool[] confirms) : IConsoleIO
    {
        private readonly Queue<bool> _confirms = new(confirms);
        public List<string> Warnings { get; } = new();
        public string Ask(string question, string? defaultValue = null) => defaultValue ?? "";
        public int Choose(string question, IReadOnlyList<string> options) => 0;
        public bool ConfirmCo(string question) => _confirms.Count > 0 && _confirms.Dequeue();
        public void Info(string text) { }
        public void Warn(string text) => Warnings.Add(text);
    }
}
