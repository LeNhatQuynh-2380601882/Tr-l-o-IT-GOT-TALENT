using InitTool.Ai;
using InitTool.Detect;
using InitTool.Plan;
using static InitTool.Tests.PlanTestData;

namespace InitTool.Tests;

public class SecurityFixTests
{
    private const string Key = "SECRETKEY0123456789SECRETKEY0123456789SECRETKE";

    [Fact]
    public void ToString_of_changeset_and_filechange_never_prints_key_or_content()
    {
        var f = new FileChange(".env.tro-ly-ai", null, $"TRO_LY_AI_KEY={Key}\n", false);
        var cs = new ChangeSet(new[] { f }, new[] { ".env.tro-ly-ai" }, Key);
        Assert.DoesNotContain(Key, $"{cs}");
        Assert.DoesNotContain(Key, $"{f}");
        Assert.DoesNotContain(Key, cs.ToString() + string.Join("|", cs.Files));
        Assert.Contains(".env.tro-ly-ai", $"{f}");
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("Admin")]
    [InlineData("root")]
    public void Render_values_reject_ai_role_outside_guest_staff_manager(string aiRole)
    {
        var a = Answers(Detection("php"), roleMap: new Dictionary<string, RoleMapping> { ["x"] = new(aiRole, null) });
        Assert.Throws<InvalidOperationException>(() => TemplateRenderer.BuildValues(a, "k"));
    }

    [Fact]
    public void Php_template_throws_on_json_errors()
    {
        var t = File.ReadAllText(Path.Combine(ProfilesDir, "templates/php/ai-token.php.tmpl"));
        Assert.Equal(2, t.Split("JSON_THROW_ON_ERROR").Length - 1);
        Assert.Contains("echo json_encode(['token' => $token], JSON_THROW_ON_ERROR);", t);
        Assert.Contains("$flags = JSON_UNESCAPED_SLASHES | JSON_UNESCAPED_UNICODE | JSON_THROW_ON_ERROR;", t);
    }

    [Theory]
    [InlineData("ai-tro-ly.config.php")]
    [InlineData("api/ai-tro-ly.config.php")]
    [InlineData("appsettings.TroLyAi.json")]
    [InlineData(".env.tro-ly-ai")]
    public void Key_files_are_forbidden_for_tier2(string path) => Assert.True(SecretRedactor.IsForbiddenFile(path));

    [Theory]
    [InlineData("ai-tro-ly.config.php")]
    [InlineData("AI-TRO-LY.CONFIG.PHP")]
    public void Planner_rejects_endpoint_equal_to_key_file(string path)
    {
        var root = NewProject();
        var d = Detection("php") with { EndpointPath = path };
        Assert.Throws<InvalidOperationException>(() => PlanOf(root, Answers(d)));
    }

    [Theory]
    [InlineData("node", ".env.tro-ly-ai")]
    [InlineData("python-flask", ".env.tro-ly-ai")]
    [InlineData("python-django", ".env.tro-ly-ai")]
    public void Node_python_always_get_key_file_note(string template, string _)
    {
        var root = NewProject(Layout, ("app.js", "const app = express();\n"));
        var reg = new Registration("app.js", @"=\s*express\(\)", "app.use(x);");
        var cs = PlanOf(root, Answers(Detection(template, registration: template == "node" ? reg : null)));
        Assert.Contains("Giu file khoa (.env.tro-ly-ai) ngoai thu muc web tinh; khong cho may chu web phuc vu file nay.", cs.ManualNotes);
    }

    [Fact]
    public void Php_gets_front_controller_note_and_aspnet_none()
    {
        var root = NewProject();
        Assert.Contains("Neu website dung front controller (moi request qua index.php), hay goi truc tiep file endpoint hoac them route.",
            PlanOf(root, Answers(Detection("php"))).ManualNotes);
        Assert.Empty(PlanOf(root, Answers(Detection("aspnet"))).ManualNotes);
    }
}
