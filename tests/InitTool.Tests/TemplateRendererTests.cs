using System.Text;
using System.Text.Json;
using InitTool.Detect;
using InitTool.Plan;
using static InitTool.Tests.PlanTestData;
using static InitTool.Tests.TemplateRuntimeTests;

namespace InitTool.Tests;

/// <summary>Ten vai tro / gia tri phong ban cua website thanh khoa trong ma sinh ra: phai duoc thoat dung o moi ngon ngu.</summary>
public class TemplateRendererTests
{
    // co ' " \ $ { va chuoi gia placeholder
    private const string Nasty = "a'b\"c\\d$e{f{{SITE_ID}}";
    private const string NastyRoleCode = "ky-thuat";

    private static (DirectoryInfo Root, ChangeSet Cs) GenerateNasty(string template)
        => Generate(template, perUser: true,
            roleMap: new Dictionary<string, RoleMapping> { [""] = new("guest", null), [Nasty] = new("staff", null) },
            deptMap: new Dictionary<string, string> { [Nasty] = NastyRoleCode });

    [Fact]
    public void Php_literals_are_single_quoted_with_backslash_and_quote_escaped()
    {
        var (root, _) = GenerateNasty("php");
        var code = File.ReadAllText(Path.Combine(root.FullName, "api/ai-token.php"));
        const string lit = "'a\\'b\"c\\\\d$e{f{{SITE_ID}}'"; // 'a\'b"c\\d$e{f{{SITE_ID}}'
        Assert.Contains(lit + " => ['staff', null]", code);
        Assert.Contains(lit + " => 'ky-thuat'", code);
        Assert.DoesNotContain("\"a'b", code);
    }

    [RuntimeFact("node")]
    public void Node_code_with_nasty_keys_parses_and_roundtrips()
    {
        var (root, cs) = GenerateNasty("node");
        File.WriteAllText(Path.Combine(root.FullName, "k.txt"), Nasty, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(root.FullName, "run.js"), """
            const k = require('fs').readFileSync(__dirname + '/k.txt', 'utf8');
            console.log(JSON.stringify(require('./routes/ai-token.js').signAiToken('42', k, k)));
            """);
        Run("node", "--check routes/ai-token.js", root.FullName);
        AssertStaff(JsonSerializer.Deserialize<string>(Run("node", "run.js", root.FullName)), cs, "42", NastyRoleCode);
    }

    [RuntimeFact("python")]
    public void Python_code_with_nasty_keys_parses_and_roundtrips()
    {
        foreach (var template in new[] { "python-flask", "python-django" })
        {
            var (root, cs) = GenerateNasty(template);
            File.WriteAllText(Path.Combine(root.FullName, "k.txt"), Nasty, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(root.FullName, "run.py"), """
                import ast, json, ai_token
                ast.parse(open('ai_token.py', encoding='utf-8').read())
                k = open('k.txt', encoding='utf-8').read()
                print(json.dumps(ai_token.sign_ai_token('42', k, k)))
                """);
            AssertStaff(JsonSerializer.Deserialize<string>(Run("python", "-B run.py", root.FullName)), cs, "42", NastyRoleCode);
        }
    }

    [Fact]
    public void Csharp_code_with_nasty_keys_compiles_and_roundtrips()
    {
        var (root, cs) = GenerateNasty("aspnet");
        var type = CompileController(File.ReadAllText(Path.Combine(root.FullName, "Controllers/AiTokenController.cs")));
        var token = (string?)type.GetMethod("Sign")!.Invoke(null, new object?[] { "42", Nasty, Nasty, cs.SiteKey });
        AssertStaff(token, cs, "42", NastyRoleCode);
    }

    [Fact]
    public void Literal_helpers_escape_for_each_language()
    {
        Assert.Equal("'a\\'b\\\\c'", TemplateRenderer.Literal("php", "a'b\\c"));
        Assert.Equal("\"a'b\\\"c\\\\d\\n\"", TemplateRenderer.Literal("node", "a'b\"c\\d\n"));
        Assert.Equal("\"a'b\\\"c\\\\d\\n\"", TemplateRenderer.Literal("python", "a'b\"c\\d\n"));
        Assert.Equal("\"a'b\\\"c\\\\d\\n\"", TemplateRenderer.Literal("csharp", "a'b\"c\\d\n"));
        Assert.Equal("\"Phòng Kỹ thuật\"", TemplateRenderer.Literal("csharp", "Phòng Kỹ thuật"));
    }
}
