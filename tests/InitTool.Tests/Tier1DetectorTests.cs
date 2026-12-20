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
    public void Profiles_use_correct_widget_path()
    {
        var profiles = ProfileLoader.LoadAll(ProfilesDir);
        Assert.Equal(5, profiles.Count);

        foreach (var file in Directory.GetFiles(ProfilesDir, "*.yaml", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            Assert.False(text.Contains("/widget.js\"") && !text.Contains("/widget/"), file);
        }
    }
}
