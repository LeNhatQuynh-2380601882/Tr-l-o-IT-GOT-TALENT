using InitTool.Detect;
using InitTool.Plan;
using InitTool.Scan;
using static InitTool.Tests.PlanTestData;

namespace InitTool.Tests;

public class PlannerTests
{
    private const string Tag = "<script src=\"http://localhost:8080/widget/widget.js\" data-api=\"http://localhost:8080\" data-token-url=\"/api/ai-token.php\"></script>";

    [Fact]
    public void Widget_inserted_before_last_body_case_insensitive()
    {
        var root = NewProject("<html><body>a</body>\n<p>giua</p>\n</BODY></html>\n");
        var cs = PlanOf(root, Answers(Detection("php")));

        var layout = cs.Files.Single(f => f.RelPath == LayoutPath);
        Assert.Contains(Tag + "</BODY>", layout.NewContent);
        Assert.Equal(1, layout.NewContent.Split("widget/widget.js").Length - 1);
        Assert.Contains("a</body>\n", layout.NewContent); // </body> dau tien khong bi dong vao
        Assert.NotNull(layout.OldContent);
        Assert.False(layout.AiWritten);
    }

    [Fact]
    public void Layout_without_body_is_rejected()
    {
        var root = NewProject("<html><p>khong co than trang</p></html>");
        var ex = Assert.Throws<InvalidOperationException>(() => PlanOf(root, Answers(Detection("php"))));
        Assert.Contains("</body>", ex.Message);
    }

    [Fact]
    public void Planner_skips_layout_already_containing_widget()
    {
        var root = NewProject("<body><script src=\"http://x/widget/widget.js\"></script></body>");
        var cs = PlanOf(root, Answers(Detection("php")));
        Assert.DoesNotContain(cs.Files, f => f.RelPath == LayoutPath);
        Assert.Contains(cs.Files, f => f.RelPath == "api/ai-token.php"); // endpoint van duoc tao
    }

    [Fact]
    public void Key_file_gitignored_and_not_in_code()
    {
        var root = NewProject();
        var cs = PlanOf(root, Answers(Detection("php")));

        Assert.Contains("ai-tro-ly.config.php", cs.GitignoreLines);
        Assert.Contains(".tro-ly-ai-backup/", cs.GitignoreLines);
        Assert.True(cs.SiteKey.Length >= 32);
        var withKey = cs.Files.Where(f => f.NewContent.Contains(cs.SiteKey)).Select(f => f.RelPath).ToList();
        Assert.Equal(new[] { "ai-tro-ly.config.php" }, withKey);
    }

    [Theory]
    [InlineData("php", "ai-tro-ly.config.php")]
    [InlineData("aspnet", "appsettings.TroLyAi.json")]
    [InlineData("node", ".env.tro-ly-ai")]
    [InlineData("python-flask", ".env.tro-ly-ai")]
    [InlineData("python-django", ".env.tro-ly-ai")]
    public void Key_file_name_depends_on_language(string template, string keyFile)
    {
        var root = NewProject();
        var cs = PlanOf(root, Answers(Detection(template)));
        Assert.Contains(keyFile, cs.GitignoreLines);
        var key = cs.Files.Single(f => f.RelPath == keyFile);
        Assert.Contains(cs.SiteKey, key.NewContent);
        Assert.Contains("site-1", key.NewContent);
        Assert.Null(key.OldContent);
        Assert.Single(cs.Files, f => f.NewContent.Contains(cs.SiteKey));
    }

    [Fact]
    public void Site_key_is_48_chars_url_safe_and_fresh_each_time()
    {
        var root = NewProject();
        var a = PlanOf(root, Answers(Detection("php"))).SiteKey;
        var b = PlanOf(root, Answers(Detection("php"))).SiteKey;
        Assert.Equal(48, a.Length);
        Assert.Matches("^[A-Za-z0-9_-]{48}$", a);
        Assert.NotEqual(a, b);
    }

    [Theory] // ngon ngu ngoai php/csharp/node/python: khong sinh file endpoint, chi widget + file khoa + huong dan JWT day du
    [InlineData("go", "ai_token.go")]
    [InlineData("khac", "")]
    public void Unknown_language_plans_widget_key_file_and_jwt_guide_only(string language, string endpointPath)
    {
        var root = NewProject();
        var d = Detection("tu-viet") with { Language = language, EndpointPath = endpointPath };

        var cs = PlanOf(root, Answers(d), "iss-rieng", "aud-rieng");

        Assert.Equal(new[] { ".env.tro-ly-ai", LayoutPath }, cs.Files.Select(f => f.RelPath).OrderBy(x => x, StringComparer.Ordinal));
        Assert.DoesNotContain(cs.Files, f => f.RelPath.EndsWith(".go") || f.RelPath.EndsWith(".js"));
        Assert.Contains("data-token-url=\"/api/ai-token\"", cs.Files.Single(f => f.RelPath == LayoutPath).NewContent);
        Assert.Contains(".env.tro-ly-ai", cs.GitignoreLines);
        Assert.Contains(ChangePlanner.BackupIgnore, cs.GitignoreLines);

        var guide = Assert.Single(cs.ManualNotes, n => n.Contains("HS256"));
        foreach (var must in new[]
        {
            "\"alg\":\"HS256\"", "\"typ\":\"JWT\"", "\"kid\":\"site-1\"",
            "sub", "role", "department_code", "\"iss\": \"iss-rieng\"", "\"aud\": \"aud-rieng\"", "iat", "nbf", "exp = iat + 600",
            ".env.tro-ly-ai", "TRO_LY_AI_KEY", "admin", "{\"token\": null}", "{\"token\": \"<jwt>\"}", "Cache-Control: no-store",
            "http://localhost:8080/api/ai-token", "'it' -> staff", "ky-thuat",
        })
            Assert.Contains(must, guide);
        Assert.DoesNotContain(cs.SiteKey, guide);
    }

    [Fact] // I6: iss/aud lay tu .env cua loi (JWT_ISSUER/JWT_AUDIENCE), khong phai hang so
    public void Custom_issuer_and_audience_go_into_generated_endpoint()
    {
        foreach (var template in new[] { "php", "node", "aspnet", "python-flask" })
        {
            var root = NewProject();
            var d = Detection(template);
            var cs = PlanOf(root, Answers(d), "iss-rieng", "aud-rieng");
            var ep = cs.Files.Single(f => f.RelPath == d.EndpointPath).NewContent;
            Assert.Contains("iss-rieng", ep);
            Assert.Contains("aud-rieng", ep);
            Assert.DoesNotContain("web-chu", ep);
            Assert.DoesNotContain("'tro-ly-ai'", ep);
            Assert.DoesNotContain("\"tro-ly-ai\"", ep);
        }
    }

    [Fact]
    public void Template_endpoint_is_not_flagged_but_ai_proposed_expressions_are()
    {
        var root = NewProject();
        Assert.False(PlanOf(root, Answers(Detection("php"))).Files.Single(f => f.RelPath == "api/ai-token.php").AiWritten);
        var ai = PlanOf(root, Answers(Detection("php", profileName: "tu-sinh-x"))).Files.Single(f => f.RelPath == "api/ai-token.php");
        Assert.True(ai.AiWritten);
    }

    [Fact]
    public void Render_fails_on_missing_placeholder()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            TemplateRenderer.Render("a {{SITE_ID}} b {{CON_THIEU}}", new Dictionary<string, string> { ["SITE_ID"] = "x" }));
        Assert.Contains("CON_THIEU", ex.Message);
        Assert.Equal("a x b", TemplateRenderer.Render("a {{SITE_ID}} b", new Dictionary<string, string> { ["SITE_ID"] = "x", ["THUA"] = "y" }));
    }

    [Fact]
    public void Render_does_not_expand_placeholders_inside_values()
    {
        var r = TemplateRenderer.Render("{{A}}|{{B}}", new Dictionary<string, string> { ["A"] = "{{B}}", ["B"] = "ok" });
        Assert.Equal("{{B}}|ok", r);
    }

    [Fact]
    public void Planner_refuses_to_overwrite_existing_endpoint_even_if_scan_does_not_list_it()
    {
        var root = NewProject(Layout, ("api/ai-token.php", "<?php // cua nguoi dung"));
        var staleScan = new ProjectScan(root.FullName, new[] { LayoutPath }); // quet cu, khong thay file
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ChangePlanner.Plan(Answers(Detection("php")), staleScan, CoreUrl, ProfilesDir));
        Assert.Contains("api/ai-token.php", ex.Message);
        Assert.Equal("<?php // cua nguoi dung", File.ReadAllText(Path.Combine(root.FullName, "api/ai-token.php")));
    }

    [Fact]
    public void Planner_refuses_existing_key_file()
    {
        var root = NewProject(Layout, ("ai-tro-ly.config.php", "<?php return [];"));
        Assert.Throws<InvalidOperationException>(() => PlanOf(root, Answers(Detection("php"))));
    }

    [Theory]
    [InlineData("../evil.php")]
    [InlineData("a/../../evil.php")]
    [InlineData("/abs/evil.php")]
    [InlineData("C:/evil.php")]
    public void Planner_refuses_endpoint_path_outside_root(string path)
    {
        var root = NewProject();
        var d = Detection("php") with { EndpointPath = path };
        Assert.Throws<InvalidOperationException>(() => PlanOf(root, Answers(d)));
    }

    [Fact]
    public void Registration_line_inserted_after_first_match_only()
    {
        var root = NewProject(Layout, ("app.js", "const express = require('express');\nconst app = express();\nconst other = express();\napp.listen(1);\n"));
        var reg = new Registration("app.js", @"^.*=\s*express\(\)\s*;?\s*$", "app.use('/api/ai-token', require('./routes/ai-token'));");
        var cs = PlanOf(root, Answers(Detection("node", registration: reg)));

        var app = cs.Files.Single(f => f.RelPath == "app.js");
        Assert.Equal("const express = require('express');\nconst app = express();\napp.use('/api/ai-token', require('./routes/ai-token'));\nconst other = express();\napp.listen(1);\n", app.NewContent);
        Assert.NotNull(app.OldContent);
        Assert.False(app.AiWritten);
        Assert.DoesNotContain(cs.ManualNotes, n => n.Contains("dang ky"));
    }

    [Fact]
    public void Registration_is_not_duplicated_when_line_already_present()
    {
        var line = "app.use('/api/ai-token', require('./routes/ai-token'));";
        var root = NewProject(Layout, ("app.js", "const app = express();\n" + line + "\n"));
        var cs = PlanOf(root, Answers(Detection("node", registration: new Registration("app.js", @"=\s*express\(\)", line))));
        Assert.DoesNotContain(cs.Files, f => f.RelPath == "app.js");
    }

    [Fact]
    public void Ai_sourced_registration_marks_edited_file_as_ai_written()
    {
        var root = NewProject(Layout, ("app.js", "const app = express();\n"));
        var reg = new Registration("app.js", @"=\s*express\(\)", "app.use('/api/ai-token', require('./routes/ai-token'));");
        var cs = PlanOf(root, Answers(Detection("node", registration: reg, profileName: "tu-sinh-x")));
        Assert.True(cs.Files.Single(f => f.RelPath == "app.js").AiWritten);
    }

    [Fact]
    public void Missing_registration_makes_no_edit_and_adds_manual_note()
    {
        var root = NewProject(Layout, ("app.js", "const app = express();\n"));
        var cs = PlanOf(root, Answers(Detection("node")));
        Assert.DoesNotContain(cs.Files, f => f.RelPath == "app.js");
        var note = Assert.Single(cs.ManualNotes, n => n.Contains("dang ky"));
        Assert.Contains("routes/ai-token.js", note);
        Assert.Contains("/api/ai-token", note);
    }

    [Fact]
    public void Registration_regex_without_match_adds_manual_note_and_leaves_file()
    {
        var root = NewProject(Layout, ("app.js", "khong khop dong nao\n"));
        var reg = new Registration("app.js", @"^zzz$", "app.use(x);");
        var cs = PlanOf(root, Answers(Detection("node", registration: reg)));
        Assert.DoesNotContain(cs.Files, f => f.RelPath == "app.js");
        Assert.Single(cs.ManualNotes, n => n.Contains("dong khop"));
    }

    [Fact]
    public void Aspnet_needs_no_registration_and_no_manual_note()
    {
        var root = NewProject();
        var cs = PlanOf(root, Answers(Detection("aspnet")));
        Assert.Empty(cs.ManualNotes);
    }

    [Theory]
    [InlineData("php")]
    [InlineData("aspnet")]
    [InlineData("node")]
    [InlineData("python-flask")]
    [InlineData("python-django")]
    public void Every_template_renders_without_leftover_placeholders_even_without_role_and_department_expr(string template)
    {
        var root = NewProject();
        var cs = PlanOf(root, Answers(Detection(template, withRoleDept: false)));
        var ep = cs.Files.Single(f => f.RelPath == Detection(template).EndpointPath);
        Assert.DoesNotContain("{{", ep.NewContent);
        Assert.False(ep.AiWritten);
    }

    [Fact]
    public void Widget_tag_attributes_are_html_encoded()
    {
        var root = NewProject();
        var d = Detection("php") with { EndpointUrl = "/a\"><script>x</script>" };
        var layout = PlanOf(root, Answers(d)).Files.Single(f => f.RelPath == LayoutPath);
        Assert.DoesNotContain("<script>x", layout.NewContent);
        Assert.Contains("data-token-url=\"/a&quot;&gt;&lt;script&gt;x&lt;/script&gt;\"", layout.NewContent);
    }

    [Fact]
    public void Planner_does_not_write_anything_to_disk()
    {
        var root = NewProject();
        var before = Directory.GetFiles(root.FullName, "*", SearchOption.AllDirectories).Length;
        PlanOf(root, Answers(Detection("php")));
        Assert.Equal(before, Directory.GetFiles(root.FullName, "*", SearchOption.AllDirectories).Length);
    }
}
