using InitTool.Detect;
using InitTool.Scan;

namespace InitTool.Tests;

public class Tier3Tests : IDisposable
{
    private readonly string _tmp = Directory.CreateTempSubdirectory("tier3").FullName;
    public void Dispose() => Directory.Delete(_tmp, true);

    private string MakeSite(string folder, params (string Path, string Content)[] files)
    {
        var root = Path.Combine(_tmp, folder);
        Directory.CreateDirectory(root);
        foreach (var (rel, content) in files)
        {
            var full = Path.Combine(root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }
        return root;
    }

    private ProjectScan PhpSite(string folder = "site") =>
        ProjectScanner.Scan(MakeSite(folder, ("views/footer.php", "</body>"), ("includes/header.php", "x"), (".env", "A=1"), ("keys/server.key", "k")));

    private static DetectionResult Detected(string language = "php", string? layout = "views/footer.php", string? userId = "$_SESSION['user_id']",
        string? role = "$_SESSION['role']", string? dept = null, string[]? roles = null, string[]? depts = null) =>
        new("php", language, Confidence.Cao, layout, userId, role, dept, roles ?? new[] { "user", "it" }, depts ?? Array.Empty<string>(),
            "api/ai-token.php", "/api/ai-token.php", "php", null, Array.Empty<string>());

    [Fact]
    public void Asks_missing_layout_and_user_expr()
    {
        var io = new ScriptedConsoleIO()
            .Pick(0, 1, 2) // ngon ngu php; user -> staff; it -> manager
            .Answer("views/missing.php", "views/footer.php",   // layout: sai roi dung
                    "$_SESSION['uid']", "$_SESSION['role']",
                    "user, it, user",                          // danh sach vai tro (trung bi gop)
                    "ky-thuat", "ky-thuat",                    // ma phong ban cho user, it
                    "Ky thuat", "http://localhost:8080");

        var result = Tier3Questions.Complete(null, PhpSite(), io);

        Assert.Equal("php", result.Detection.Language);
        Assert.Equal("views/footer.php", result.Detection.LayoutFile);
        Assert.Equal("$_SESSION['uid']", result.Detection.UserIdExpr);
        Assert.Equal("$_SESSION['role']", result.Detection.RoleExpr);
        Assert.Equal(new[] { "user", "it" }, result.Detection.Roles);
        Assert.Equal(new RoleMapping("staff", "ky-thuat"), result.RoleMap["user"]);
        Assert.Equal(new RoleMapping("manager", "ky-thuat"), result.RoleMap["it"]);
        Assert.Equal("http://localhost:8080", result.SiteOrigin);
        Assert.Contains(io.Asked, a => a.Question.Contains("layout"));
        Assert.Contains(io.Warnings, w => w.Contains("views/missing.php"));
    }

    [Fact]
    public void Department_per_user_when_field_found()
    {
        var detected = Detected(dept: "$_SESSION['department']", depts: new[] { "IT", "KD" });
        var io = new ScriptedConsoleIO()
            .Pick(1, 1) // user -> staff, it -> staff
            .Answer("ky-thuat", "kinh-doanh", "Ky thuat", "Kinh doanh", "");

        var result = Tier3Questions.Complete(detected, PhpSite(), io);

        Assert.True(result.DepartmentPerUser);
        Assert.Equal("ky-thuat", result.DepartmentMap["IT"]);
        Assert.Equal("kinh-doanh", result.DepartmentMap["KD"]);
        Assert.Equal(new RoleMapping("staff", null), result.RoleMap["it"]);
        Assert.Equal(2, io.Asked.Count(a => a.Question.StartsWith("Ma phong ban")));      // chi hoi theo gia tri phong ban
        Assert.DoesNotContain(io.Asked, a => a.Question.Contains("vai tro 'it'") && a.Question.Contains("Ma phong ban"));
        Assert.Equal(new[] { ("ky-thuat", "Ky thuat"), ("kinh-doanh", "Kinh doanh") }, result.Departments);
        Assert.DoesNotContain(io.Warnings, w => w.Contains("chung mot phong"));
    }

    [Fact]
    public void Fixed_department_warns()
    {
        var io = new ScriptedConsoleIO()
            .Pick(1)
            .Answer("ky-thuat", "", "");

        var result = Tier3Questions.Complete(Detected(roles: new[] { "it" }), PhpSite(), io);

        Assert.False(result.DepartmentPerUser);
        Assert.Contains(io.Warnings, w => w.Contains("chung mot phong"));
        Assert.Equal(new RoleMapping("staff", "ky-thuat"), result.RoleMap["it"]);
        Assert.Empty(result.DepartmentMap);
        Assert.Equal(new[] { ("ky-thuat", "ky-thuat") }, result.Departments); // ten mac dinh = ma
    }

    [Fact]
    public void Guest_option_for_not_logged_in_is_implicit()
    {
        var io = new ScriptedConsoleIO().Pick(1, 1);

        var result = Tier3Questions.Complete(Detected(), PhpSite(), io);

        Assert.Equal(new RoleMapping("guest", null), result.RoleMap[""]);
        Assert.DoesNotContain(io.ChooseQuestions, q => q.Contains("''"));
    }

    [Fact]
    public void Role_menu_never_offers_admin_and_notes_admin_roles()
    {
        var io = new ScriptedConsoleIO().Pick(0, 1);

        var result = Tier3Questions.Complete(Detected(roles: new[] { "Administrator", "user" }), PhpSite(), io);

        Assert.DoesNotContain(io.ChooseOptions, o => o.Contains("admin", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("guest", result.RoleMap["Administrator"].AiRole);
        Assert.Contains(io.Output, o => o.Contains("Administrator") && o.Contains("/ai-admin") && o.Contains("Khach"));
        Assert.DoesNotContain(io.Output, o => o.Contains("'user'") && o.Contains("/ai-admin"));
    }

    [Fact]
    public void Site_id_from_folder_slug()
    {
        var scan = PhpSite("IS014-Helpdesk");
        var io = new ScriptedConsoleIO().Pick(1).Answer("Ky Thuat", "ky-thuat");

        var result = Tier3Questions.Complete(Detected(roles: new[] { "it" }), scan, io);

        Assert.Equal("is014-helpdesk", result.SiteId);
        Assert.Equal("ky-thuat", result.RoleMap["it"].DepartmentCode);
        Assert.Contains(io.Warnings, w => w.Contains("Ky Thuat"));
    }

    [Fact]
    public void Origin_suggested_from_launchSettings()
    {
        var root = MakeSite("Web", ("Properties/launchSettings.json", """
            {
              // chu thich cua Visual Studio
              "profiles": {
                "IIS Express": { "commandName": "IISExpress" },
                "Web": { "commandName": "Project", "applicationUrl": "https://localhost:7001;http://localhost:5001" }
              }
            }
            """), ("Views/Shared/_Layout.cshtml", "</body>"));
        var io = new ScriptedConsoleIO().Pick(1, 1);

        var result = Tier3Questions.Complete(Detected(language: "csharp", layout: "Views/Shared/_Layout.cshtml", userId: "User.Identity.Name", role: "User.FindFirstValue(ClaimTypes.Role)"),
            ProjectScanner.Scan(root), io);

        Assert.Equal("https://localhost:7001", io.Asked.Single(a => a.Question.Contains("Dia chi goc")).Default);
        Assert.Equal("https://localhost:7001", result.SiteOrigin);
    }

    [Fact]
    public void Origin_defaults_to_localhost_and_rejects_paths_and_non_http()
    {
        var io = new ScriptedConsoleIO().Pick(1, 1)
            .Answer("ky-thuat", "ky-thuat", "", "http://localhost/app", "ftp://localhost", "localhost:80", "https://user:pw@x.vn", "http://localhost:5000/");

        var result = Tier3Questions.Complete(Detected(), PhpSite(), io);

        Assert.Equal("http://localhost", io.Asked.Last(a => a.Question.Contains("Dia chi goc")).Default);
        Assert.Equal("http://localhost:5000", result.SiteOrigin);
        Assert.Equal(4, io.Warnings.Count(w => w.Contains("Dia chi goc")));
    }

    [Fact]
    public void Layout_must_be_relative_existing_and_not_forbidden()
    {
        var io = new ScriptedConsoleIO().Pick(1, 1)
            .Answer("keys/server.key", ".env", "/etc/passwd", "C:\\x\\footer.php", "../x/footer.php", "views\\footer.php");

        var result = Tier3Questions.Complete(Detected(layout: null), PhpSite(), io);

        Assert.Equal("views/footer.php", result.Detection.LayoutFile);
        Assert.Equal(5, io.Warnings.Count(w => !w.Contains("chung mot phong")));
    }

    [Theory]
    [InlineData("$_GET['x']")]
    [InlineData("$_SESSION['a']; system('x')")]
    [InlineData("$a`id`")]
    [InlineData("$_SESSION['__x']")]
    public void Unsafe_typed_php_expression_is_asked_again(string bad)
    {
        var io = new ScriptedConsoleIO().Pick(1, 1).Answer(bad, "$_SESSION['id']");

        var result = Tier3Questions.Complete(Detected(userId: null), PhpSite(), io);

        Assert.Equal("$_SESSION['id']", result.Detection.UserIdExpr);
        Assert.Single(io.Warnings, w => w.Contains("khong an toan"));
    }

    [Fact] // ngon ngu khac: init khong sinh code nen khong hoi bieu thuc (nguoi dung tu viet endpoint theo huong dan)
    public void Unknown_language_does_not_ask_expressions()
    {
        var io = new ScriptedConsoleIO().Pick(1, 0).Answer("ky-thuat", "Ky thuat", "http://localhost:8080");

        var result = Tier3Questions.Complete(Detected(language: "go", userId: null, role: null), PhpSite(), io);

        Assert.Null(result.Detection.UserIdExpr);
        Assert.DoesNotContain(io.Asked, a => a.Question.Contains("Bieu thuc"));
        Assert.Equal(new RoleMapping("staff", "ky-thuat"), result.RoleMap["user"]);
    }

    [Fact]
    public void Blank_site_can_choose_other_language_and_write_endpoint_itself()
    {
        var io = new ScriptedConsoleIO()
            .Pick(4, 1, 0) // Khac; it -> staff; user -> guest
            .Answer("views/footer.php", "token", "/api/token", // URL sai (thieu /) roi dung
                    "it, user", "ky-thuat", "Ky thuat", "http://localhost:8080");

        var result = Tier3Questions.Complete(null, PhpSite(), io);

        Assert.Contains("Khac (tu viet endpoint)", io.ChooseOptions);
        Assert.Equal("khac", result.Detection.Language);
        Assert.Equal(Tier2AiProposer.ManualTemplate, result.Detection.TemplateName);
        Assert.Equal("/api/token", result.Detection.EndpointUrl);
        Assert.Equal("", result.Detection.EndpointPath);
        Assert.Null(result.Detection.UserIdExpr);
        Assert.DoesNotContain(io.Asked, a => a.Question.Contains("Bieu thuc"));
        Assert.Contains(io.Warnings, w => w.Contains("token"));
        Assert.Equal(new RoleMapping("staff", "ky-thuat"), result.RoleMap["it"]);
    }

    [Fact]
    public void Gives_up_after_too_many_invalid_answers()
    {
        var io = new ScriptedConsoleIO(); // khong co kich ban: Ask tra "" mai mai
        Assert.Throws<InvalidOperationException>(() => Tier3Questions.Complete(Detected(layout: null), PhpSite(), io));
        Assert.Equal(Tier3Questions.MaxAttempts, io.Asked.Count);
    }

    [Fact]
    public void Ai_supplied_role_with_code_characters_is_dropped_with_warning()
    {
        var io = new ScriptedConsoleIO().Pick(1);

        var result = Tier3Questions.Complete(Detected(roles: new[] { "x'; system('id'); '", "it" }), PhpSite(), io);

        Assert.Equal(new[] { "it" }, result.Detection.Roles);
        Assert.DoesNotContain(result.RoleMap.Keys, k => k.Contains('\''));
        Assert.Contains(io.Warnings, w => w.Contains("1") && w.Contains("vai tro"));
        Assert.DoesNotContain(io.Output, o => o.Contains("system("));
    }

    [Fact]
    public void Ai_supplied_department_value_with_underscores_is_dropped()
    {
        var io = new ScriptedConsoleIO().Pick(1, 1).Answer("ky-thuat");

        var result = Tier3Questions.Complete(Detected(dept: "$_SESSION['d']", depts: new[] { "__class__", "IT" }), PhpSite(), io);

        Assert.Equal(new[] { "IT" }, result.Detection.DepartmentValues);
        Assert.Equal(new[] { "IT" }, result.DepartmentMap.Keys);
    }

    [Fact]
    public void Typed_role_with_quote_is_asked_again_and_vietnamese_is_accepted()
    {
        var io = new ScriptedConsoleIO().Pick(1, 1).Answer("a\"b, it", "Nh\u00e2n vi\u00ean, K\u1ef9 thu\u1eadt", "", "", "");

        var result = Tier3Questions.Complete(Detected(roles: Array.Empty<string>()), PhpSite(), io);

        Assert.Equal(new[] { "Nh\u00e2n vi\u00ean", "K\u1ef9 thu\u1eadt" }, result.Detection.Roles);
        Assert.Single(io.Warnings, w => w.Contains("khong hop le"));
    }

    [Fact]
    public void Typed_role_with_double_underscore_is_rejected()
    {
        var io = new ScriptedConsoleIO().Pick(1).Answer("__class__", "it", "", "");

        var result = Tier3Questions.Complete(Detected(roles: Array.Empty<string>()), PhpSite(), io);

        Assert.Equal(new[] { "it" }, result.Detection.Roles);
    }

    [Fact]
    public void Department_display_name_is_sanitized()
    {
        var io = new ScriptedConsoleIO().Pick(1).Answer("ky-thuat", "Ky\u0001 thuat" + new string('x', 200));

        var result = Tier3Questions.Complete(Detected(roles: new[] { "it" }), PhpSite(), io);

        var name = result.Departments.Single().Name;
        Assert.DoesNotContain(name, char.IsControl);
        Assert.Equal(100, name.Length);
    }
}
