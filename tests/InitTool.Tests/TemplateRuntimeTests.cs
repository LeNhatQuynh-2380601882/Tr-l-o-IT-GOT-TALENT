using System.IdentityModel.Tokens.Jwt;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using InitTool.Detect;
using InitTool.Plan;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.IdentityModel.Tokens;
using static InitTool.Tests.PlanTestData;

namespace InitTool.Tests;

/// <summary>Chay that ham ky thuan cua tung mau bang runtime that, roi kiem JWT.</summary>
public class TemplateRuntimeTests
{
    // ---------- kiem JWT ----------

    internal static JwtSecurityToken Validate(string token, ChangeSet cs, string siteId = "site-1")
    {
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        handler.ValidateToken(token, new TokenValidationParameters
        {
            ValidIssuer = "web-chu",
            ValidAudience = "tro-ly-ai",
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(cs.SiteKey)),
            ClockSkew = TimeSpan.FromSeconds(30),
        }, out var validated);
        var jwt = (JwtSecurityToken)validated;
        Assert.Equal(siteId, jwt.Header.Kid);
        Assert.Equal("HS256", jwt.Header.Alg);
        Assert.Equal(600, jwt.Payload.Expiration!.Value - jwt.Payload.IssuedAt.Subtract(DateTime.UnixEpoch).Ticks / TimeSpan.TicksPerSecond);
        Assert.NotNull(jwt.Payload.NotBefore);
        return jwt;
    }

    internal static void AssertStaff(string? token, ChangeSet cs, string sub, string dept)
    {
        Assert.NotNull(token);
        var jwt = Validate(token!, cs);
        Assert.Equal(sub, jwt.Payload["sub"]);
        Assert.Equal("staff", jwt.Payload["role"]);
        Assert.Equal(dept, jwt.Payload["department_code"]);
        Assert.Equal("web-chu", jwt.Issuer);
    }

    // ---------- Node ----------

    [RuntimeFact("node")]
    public void Node_template_signs_valid_jwt()
    {
        var (root, cs) = Generate("node", perUser: false);
        File.WriteAllText(Path.Combine(root.FullName, "run.js"), """
            const t = require('./routes/ai-token.js');
            console.log(JSON.stringify({ a: t.signAiToken('42', 'it', null), b: t.signAiToken('7', 'user', null),
              c: t.signAiToken('8', 'khong-co', null), d: t.signAiToken('9', '', null) }));
            """);
        var r = JsonDocument.Parse(Run("node", "run.js", root.FullName)).RootElement;

        AssertStaff(r.GetProperty("a").GetString(), cs, "42", "ky-thuat");
        Assert.Equal(JsonValueKind.Null, r.GetProperty("b").ValueKind);
        Assert.Equal(JsonValueKind.Null, r.GetProperty("c").ValueKind);
        Assert.Equal(JsonValueKind.Null, r.GetProperty("d").ValueKind);
    }

    [RuntimeFact("node")]
    public void Node_template_maps_department_per_user()
    {
        var (root, cs) = Generate("node", perUser: true);
        File.WriteAllText(Path.Combine(root.FullName, "run.js"), """
            const t = require('./routes/ai-token.js');
            console.log(JSON.stringify([t.signAiToken('42', 'it', 'IT'), t.signAiToken('42', 'it', 'LA'), t.signAiToken('42', 'it', null)]));
            """);
        var r = JsonDocument.Parse(Run("node", "run.js", root.FullName)).RootElement;
        AssertStaff(r[0].GetString(), cs, "42", "ky-thuat");
        Assert.DoesNotContain("department_code", Validate(r[1].GetString()!, cs).Payload.Keys); // phong ban la -> khong co claim
        Assert.DoesNotContain("department_code", Validate(r[2].GetString()!, cs).Payload.Keys);
    }

    [RuntimeFact("node")]
    public void Node_endpoint_returns_token_only_when_logged_in()
    {
        var (root, cs) = Generate("node", perUser: false);
        File.WriteAllText(Path.Combine(root.FullName, "run.js"), """
            const h = require('./routes/ai-token.js');
            function call(req) { let body = ''; const res = { setHeader() {}, end(s) { body = s; }, statusCode: 200 }; h(req, res, () => {}); return JSON.parse(body); }
            console.log(JSON.stringify([call({}), call({ session: {} }), call({ session: { user: { id: 5, role: 'it' } } }), call({ session: { user: { id: 5 } } })]));
            """);
        var r = JsonDocument.Parse(Run("node", "run.js", root.FullName)).RootElement;
        Assert.Equal(JsonValueKind.Null, r[0].GetProperty("token").ValueKind);
        Assert.Equal(JsonValueKind.Null, r[1].GetProperty("token").ValueKind);
        AssertStaff(r[2].GetProperty("token").GetString(), cs, "5", "ky-thuat");
        Assert.Equal(JsonValueKind.Null, r[3].GetProperty("token").ValueKind); // dang nhap nhung thieu vai tro -> Khach
    }

    [RuntimeFact("node")]
    public void Node_template_without_role_and_department_expr_still_runs()
    {
        var (root, _) = Generate("node", perUser: false, withRoleDept: false);
        File.WriteAllText(Path.Combine(root.FullName, "run.js"), """
            const h = require('./routes/ai-token.js');
            let body = ''; h({ session: { user: { id: 5 } } }, { setHeader() {}, end(s) { body = s; } }, () => {});
            console.log(body);
            """);
        Assert.Equal(JsonValueKind.Null, JsonDocument.Parse(Run("node", "run.js", root.FullName)).RootElement.GetProperty("token").ValueKind);
    }

    // ---------- Python ----------

    [RuntimeFact("python")]
    public void Python_flask_template_signs_valid_jwt() => PythonSigns("python-flask");

    [RuntimeFact("python")]
    public void Python_django_template_signs_valid_jwt() => PythonSigns("python-django");

    private static void PythonSigns(string template)
    {
        var (root, cs) = Generate(template, perUser: false);
        File.WriteAllText(Path.Combine(root.FullName, "run.py"), """
            import json, ai_token
            print(json.dumps([ai_token.sign_ai_token('42', 'it', None), ai_token.sign_ai_token('7', 'user', None),
                              ai_token.sign_ai_token('8', 'khong-co', None), ai_token.sign_ai_token('9', '', None)]))
            """);
        var r = JsonDocument.Parse(Run("python", "-B run.py", root.FullName)).RootElement;
        AssertStaff(r[0].GetString(), cs, "42", "ky-thuat");
        Assert.Equal(JsonValueKind.Null, r[1].ValueKind);
        Assert.Equal(JsonValueKind.Null, r[2].ValueKind);
        Assert.Equal(JsonValueKind.Null, r[3].ValueKind);
    }

    [RuntimeFact("python")]
    public void Python_templates_map_department_per_user()
    {
        foreach (var template in new[] { "python-flask", "python-django" })
        {
            var (root, cs) = Generate(template, perUser: true);
            File.WriteAllText(Path.Combine(root.FullName, "run.py"), """
                import json, ai_token
                print(json.dumps([ai_token.sign_ai_token('42', 'it', 'IT'), ai_token.sign_ai_token('42', 'it', 'LA')]))
                """);
            var r = JsonDocument.Parse(Run("python", "-B run.py", root.FullName)).RootElement;
            AssertStaff(r[0].GetString(), cs, "42", "ky-thuat");
            Assert.DoesNotContain("department_code", Validate(r[1].GetString()!, cs).Payload.Keys);
        }
    }

    // ---------- PHP (chi chay khi Docker song) ----------

    [RuntimeFact("docker", "info")]
    public void Php_template_signs_valid_jwt()
    {
        var (root, cs) = Generate("php", perUser: false);
        File.WriteAllText(Path.Combine(root.FullName, "run.php"), """
            <?php
            require __DIR__ . '/api/ai-token.php';
            echo json_encode([tla_sign_ai_token('42', 'it', null), tla_sign_ai_token('7', 'user', null)]);
            """);
        var r = JsonDocument.Parse(Run("docker", $"run --rm -v \"{root.FullName}:/w\" php:8.3-cli php /w/run.php", root.FullName, 300000)).RootElement;
        AssertStaff(r[0].GetString(), cs, "42", "ky-thuat");
        Assert.Equal(JsonValueKind.Null, r[1].ValueKind);
    }

    // ---------- ASP.NET (Roslyn) ----------

    [Fact]
    public void Aspnet_template_compiles_and_signs()
    {
        var (root, cs) = Generate("aspnet", perUser: false);
        var type = CompileController(File.ReadAllText(Path.Combine(root.FullName, "Controllers/AiTokenController.cs")));
        var sign = type.GetMethod("Sign", BindingFlags.Public | BindingFlags.Static)!;

        string? Call(string sub, string role, string? dept) => (string?)sign.Invoke(null, new object?[] { sub, role, dept, cs.SiteKey });
        AssertStaff(Call("42", "it", null), cs, "42", "ky-thuat");
        Assert.Null(Call("7", "user", null));
        Assert.Null(Call("8", "khong-co", null));
        Assert.Null(Call("9", "", null));
        Assert.Null(Call("", "it", null));
    }

    [Fact]
    public void Aspnet_template_maps_department_per_user_and_compiles_without_role_expr()
    {
        var (root, cs) = Generate("aspnet", perUser: true);
        var sign = CompileController(File.ReadAllText(Path.Combine(root.FullName, "Controllers/AiTokenController.cs")))
            .GetMethod("Sign", BindingFlags.Public | BindingFlags.Static)!;
        AssertStaff((string?)sign.Invoke(null, new object?[] { "42", "it", "IT", cs.SiteKey }), cs, "42", "ky-thuat");
        Assert.DoesNotContain("department_code", Validate((string)sign.Invoke(null, new object?[] { "42", "it", "LA", cs.SiteKey })!, cs).Payload.Keys);

        var (root2, _) = Generate("aspnet", perUser: false, withRoleDept: false);
        CompileController(File.ReadAllText(Path.Combine(root2.FullName, "Controllers/AiTokenController.cs")));
    }

    internal static Type CompileController(string source)
    {
        var tpa = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var refs = tpa.Where(p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("TroLyAiControllerTest-" + Guid.NewGuid().ToString("N"),
            new[] { CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest)) }, refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        using var ms = new MemoryStream();
        var result = compilation.Emit(ms);
        var errors = result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ToList();
        Assert.True(result.Success, "Mau C# khong bien dich duoc:\n" + string.Join("\n", errors));
        ms.Position = 0;
        var asm = AssemblyLoadContext.Default.LoadFromStream(ms);
        return asm.GetTypes().Single(t => t.Name == "AiTokenController");
    }

    // ---------- helper ----------

    internal static (DirectoryInfo Root, ChangeSet Cs) Generate(string template, bool perUser, bool withRoleDept = true,
        IReadOnlyDictionary<string, RoleMapping>? roleMap = null, IReadOnlyDictionary<string, string>? deptMap = null)
    {
        var root = NewProject();
        var d = Detection(template, withRoleDept);
        var cs = PlanOf(root, Answers(d, perUser, roleMap, deptMap));
        PlanTestData.Apply(root, cs);
        return (root, cs);
    }
}
