using InitTool.Detect;
using InitTool.Profiles;
using InitTool.Scan;

namespace InitTool.Tests;

public class Tier1DetectorTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);
    private static string ProfilesDir => Path.Combine(AppContext.BaseDirectory, "profiles");

    private static DetectionResult? Detect(string fixture)
        => Tier1Detector.Detect(ProjectScanner.Scan(Fixture(fixture)), ProfileLoader.LoadAll(ProfilesDir));

    [Fact]
    public void Php_fixture_detected_high()
    {
        var r = Detect("php-session");

        Assert.NotNull(r);
        Assert.Equal("php", r!.ProfileName);
        Assert.Equal("php", r.Language);
        Assert.Equal("views/shared/footer.php", r.LayoutFile);
        Assert.Equal("$_SESSION['user_id']", r.UserIdExpr);
        Assert.Equal("$_SESSION['user_role']", r.RoleExpr);
        Assert.Equal(new[] { "user", "it", "admin" }, r.Roles);
        Assert.Equal(Confidence.Cao, r.Confidence);
        Assert.Null(r.DepartmentExpr);
        Assert.Equal("php", r.TemplateName);
        Assert.Equal("api/ai-token.php", r.EndpointPath);
    }

    [Fact]
    public void Aspnet_fixture_detected()
    {
        var r = Detect("aspnet-identity");

        Assert.NotNull(r);
        Assert.Equal("aspnet-mvc", r!.ProfileName);
        Assert.Equal("Views/Shared/_Layout.cshtml", r.LayoutFile);
        Assert.Contains("Admin", r.Roles);
        Assert.Contains("Staff", r.Roles);
        Assert.Contains("ClaimTypes.NameIdentifier", r.UserIdExpr);
        Assert.Equal("aspnet", r.TemplateName);
        Assert.Equal("User.FindFirstValue(ClaimTypes.Role)", r.RoleExpr);
        Assert.Equal("User.FindFirstValue(ClaimTypes.NameIdentifier)", r.UserIdExpr);
        Assert.Equal(Confidence.Cao, r.Confidence);
        Assert.Contains(r.Notes, n => n.Contains("mac dinh"));
    }

    [Fact]
    public void Node_fixture_detected()
    {
        var r = Detect("node-express");

        Assert.NotNull(r);
        Assert.Equal("node-express", r!.ProfileName);
        Assert.Equal("views/layout.ejs", r.LayoutFile);
        Assert.NotNull(r.Registration);
        Assert.Equal("app.js", r.Registration!.File);
        Assert.Equal("node", r.TemplateName);
        Assert.Equal("req.session.user.id", r.UserIdExpr);
        Assert.Equal(Confidence.Cao, r.Confidence);
    }

    [Fact]
    public void Node_registration_goes_after_the_session_middleware()
    {
        // req.session chi co sau app.use(session(...)): dong dang ky phai nam SAU dong do, khong phai ngay sau express().
        var r = Detect("node-express");
        var lines = File.ReadAllLines(Path.Combine(Fixture("node-express"), "app.js"));
        var rx = new System.Text.RegularExpressions.Regex(r!.Registration!.InsertAfterRegex);
        var hit = Array.FindIndex(lines, l => rx.IsMatch(l));

        Assert.True(hit >= 0, "regex dang ky phai khop mot dong");
        Assert.Contains("session(", lines[hit]);
    }

    [Fact]
    public void Flask_fixture_detected()
    {
        var r = Detect("flask-app");

        Assert.NotNull(r);
        Assert.Equal("python-flask", r!.ProfileName);
        Assert.Equal("templates/base.html", r.LayoutFile);
        Assert.NotNull(r.Registration);
        Assert.Equal("app.py", r.Registration!.File);
        Assert.Equal("python-flask", r.TemplateName);
        Assert.Equal("session[\"user_id\"]", r.UserIdExpr);
        Assert.Equal(Confidence.Cao, r.Confidence);
    }

    [Fact]
    public void Unknown_go_not_matched()
    {
        Assert.Null(Detect("unknown-go"));
    }

    [Fact]
    public void Scanner_skips_forbidden_dirs()
    {
        var root = Path.Combine(Path.GetTempPath(), "init-scan-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var dir in new[] { "node_modules", "vendor", "bin", "obj", ".git", ".tro-ly-ai-backup", "src" })
            {
                Directory.CreateDirectory(Path.Combine(root, dir));
                File.WriteAllText(Path.Combine(root, dir, "x.js"), "x");
            }

            var scan = ProjectScanner.Scan(root);

            Assert.Equal(new[] { "src/x.js" }, scan.Files);
            Assert.Equal(root, scan.Root);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Django_fixture_detected()
    {
        var r = Detect("django-app");

        Assert.NotNull(r);
        Assert.Equal("python-django", r!.ProfileName);
        Assert.Equal("python-django", r.TemplateName);
        Assert.Equal("templates/base.html", r.LayoutFile);
        Assert.Equal("request.user.id", r.UserIdExpr);
        Assert.Equal(Confidence.Cao, r.Confidence);
        Assert.NotNull(r.Registration);
        Assert.Equal("mysite/urls.py", r.Registration!.File);
    }

    [Fact]
    public void Scanner_skips_venv_build_dirs_and_marks_truncation()
    {
        var root = Path.Combine(Path.GetTempPath(), "init-scan-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var dir in new[] { "venv", ".venv", "env", "__pycache__", ".vs", ".idea", "dist", "build", "wwwroot/lib", "a/b/c/d/e/f", "wwwroot/js" })
            {
                Directory.CreateDirectory(Path.Combine(root, dir));
                File.WriteAllText(Path.Combine(root, dir, "x.js"), "x");
            }

            var scan = ProjectScanner.Scan(root);

            Assert.Equal(new[] { "a/b/c/d/e/f/x.js", "wwwroot/js/x.js" }, scan.Files);
            Assert.False(scan.Truncated);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Scanner_truncates_breadth_first_keeping_shallow_files()
    {
        var root = Path.Combine(Path.GetTempPath(), "init-scan-" + Guid.NewGuid().ToString("N"));
        try
        {
            var deep = Path.Combine(root, "aaa");
            Directory.CreateDirectory(deep);
            for (var i = 0; i < ProjectScanner.MaxFiles; i++) File.WriteAllText(Path.Combine(deep, i + ".txt"), "");
            File.WriteAllText(Path.Combine(root, "index.php"), "");

            var scan = ProjectScanner.Scan(root);

            Assert.True(scan.Truncated);
            Assert.Equal(ProjectScanner.MaxFiles, scan.Files.Count);
            Assert.Contains("index.php", scan.Files);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Bad_profiles_are_skipped_not_fatal()
    {
        var dir = Path.Combine(Path.GetTempPath(), "init-prof-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            foreach (var f in Directory.GetFiles(ProfilesDir, "php.yaml")) File.Copy(f, Path.Combine(dir, "php.yaml"));
            File.WriteAllText(Path.Combine(dir, "a-bad-yaml.yaml"), "ten: [unclosed\n  - : :");
            File.WriteAllText(Path.Combine(dir, "a-bad-regex.yaml"),
                "ten: bad-regex\nngon_ngu: php\nnhan_dien:\n  file: [\"*.php\"]\n  noi_dung: ['(unclosed']\n");

            var profiles = ProfileLoader.LoadAll(dir);
            Assert.Contains(profiles, p => p.Ten == "php");
            Assert.DoesNotContain(profiles, p => p.Ten.Length == 0);

            var r = Tier1Detector.Detect(ProjectScanner.Scan(Fixture("php-session")), profiles);
            Assert.NotNull(r);
            Assert.Equal("php", r!.ProfileName);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Profiles_do_not_embed_widget_url()
    {
        var profiles = ProfileLoader.LoadAll(ProfilesDir);
        var names = profiles.Select(p => p.Ten).ToList();
        foreach (var expected in new[] { "php", "aspnet-mvc", "node-express", "python-flask", "python-django" })
            Assert.Contains(expected, names);

        foreach (var file in Directory.GetFiles(ProfilesDir, "*.yaml", SearchOption.AllDirectories))
            Assert.DoesNotContain("widget.js", File.ReadAllText(file));
    }
}
