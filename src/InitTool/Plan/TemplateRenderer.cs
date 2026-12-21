using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using InitTool.Detect;

namespace InitTool.Plan;

/// <summary>
/// Dien mau endpoint. Mau chi co placeholder dang {{TEN}}; Render thay mot luot (gia tri khong bi quet lai)
/// va ne loi neu con placeholder khong co gia tri.
/// BuildValues tao gia tri: ten vai tro / phong ban cua website luon duoc xuat thanh literal chuoi da thoat dung
/// cho ngon ngu dich (phong thu: dau ' " \ $ { khong the thoat ra khoi chuoi); bieu thuc nguoi dung/vai tro/phong ban
/// (da qua ExpressionSafety) duoc chen nhu ma.
/// </summary>
public static class TemplateRenderer
{
    /// <summary>Mac dinh khi .env cua loi khong co JWT_ISSUER / JWT_AUDIENCE (giong CoreOptions).</summary>
    public const string Issuer = "web-chu";
    public const string Audience = "tro-ly-ai";

    private static readonly Regex Placeholder = new(@"\{\{([A-Z0-9_]+)\}\}", RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions JsonLiteral = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Render(string template, IReadOnlyDictionary<string, string> values)
        => Placeholder.Replace(template, m =>
            values.TryGetValue(m.Groups[1].Value, out var v)
                ? v
                : throw new InvalidOperationException($"Mau con placeholder chua thay: {{{{{m.Groups[1].Value}}}}}"));

    /// <summary>Literal chuoi cho ngon ngu: php | node | python | csharp (co dau nhay bao quanh).</summary>
    public static string Literal(string language, string value)
        => language == "php"
            ? "'" + value.Replace("\\", "\\\\").Replace("'", "\\'") + "'"
            : JsonSerializer.Serialize(value, JsonLiteral); // JSON la literal hop le cua JS, Python va C#

    /// <summary>
    /// keyFileRelative: duong dan file khoa, tinh tu thu muc cua file endpoint (C#: tu thu muc goc cua ung dung).
    /// issuer/audience: gia tri loi dang kiem (JWT_ISSUER/JWT_AUDIENCE trong .env cua repo AI).
    /// </summary>
    public static Dictionary<string, string> BuildValues(IntegrationAnswers a, string keyFileRelative,
        string issuer = Issuer, string audience = Audience)
    {
        var d = a.Detection;
        var lang = d.Language;
        if (lang is not ("php" or "node" or "python" or "csharp"))
            throw new InvalidOperationException($"Khong co mau cho ngon ngu '{lang}'.");
        if (string.IsNullOrWhiteSpace(d.UserIdExpr))
            throw new InvalidOperationException("Thieu bieu thuc lay ma nguoi dung.");

        foreach (var m in a.RoleMap.Values)
            if (m.AiRole is not ("guest" or "staff" or "manager"))
                throw new InvalidOperationException("Vai tro tro ly AI khong hop le (chi guest, staff, manager).");

        var nullLiteral = lang switch { "python" => "None", _ => "null" };
        var perUser = a.DepartmentPerUser && d.DepartmentExpr is not null;

        return new Dictionary<string, string>
        {
            ["SITE_ID"] = Literal(lang, a.SiteId),
            ["ISSUER"] = Literal(lang, issuer),
            ["AUDIENCE"] = Literal(lang, audience),
            ["KEY_FILE"] = Literal(lang, keyFileRelative),
            ["ENDPOINT_URL"] = Literal(lang, d.EndpointUrl),
            ["USER_ID_EXPR"] = Code(d.UserIdExpr),
            ["ROLE_EXPR"] = d.RoleExpr is null ? Literal(lang, "") : Code(d.RoleExpr),
            ["DEPT_EXPR"] = d.DepartmentExpr is null ? nullLiteral : Code(d.DepartmentExpr),
            ["DEPT_PER_USER"] = Bool(lang, perUser),
            ["ROLE_MAP"] = RoleMap(lang, a.RoleMap),
            ["DEPT_MAP"] = DeptMap(lang, a.DepartmentMap),
        };
    }

    private static string Code(string expr)
        => expr.Any(char.IsControl) ? throw new InvalidOperationException("Bieu thuc chua ky tu dieu khien.") : expr;

    private static string Bool(string lang, bool v)
        => lang == "python" ? (v ? "True" : "False") : (v ? "true" : "false");

    private static string RoleMap(string lang, IReadOnlyDictionary<string, RoleMapping> map)
    {
        string Dept(RoleMapping m) => m.DepartmentCode is null ? (lang == "python" ? "None" : "null") : Literal(lang, m.DepartmentCode);
        return lang switch
        {
            "php" => "[" + string.Join(", ", map.Select(kv => $"{Literal(lang, kv.Key)} => [{Literal(lang, kv.Value.AiRole)}, {Dept(kv.Value)}]")) + "]",
            "node" => "[" + string.Join(", ", map.Select(kv => $"[{Literal(lang, kv.Key)}, [{Literal(lang, kv.Value.AiRole)}, {Dept(kv.Value)}]]")) + "]",
            "python" => "{" + string.Join(", ", map.Select(kv => $"{Literal(lang, kv.Key)}: ({Literal(lang, kv.Value.AiRole)}, {Dept(kv.Value)})")) + "}",
            _ => "new Dictionary<string, (string Role, string? Dept)>(StringComparer.Ordinal) { "
                 + string.Join(", ", map.Select(kv => $"[{Literal(lang, kv.Key)}] = ({Literal(lang, kv.Value.AiRole)}, {Dept(kv.Value)})")) + " }",
        };
    }

    private static string DeptMap(string lang, IReadOnlyDictionary<string, string> map) => lang switch
    {
        "php" => "[" + string.Join(", ", map.Select(kv => $"{Literal(lang, kv.Key)} => {Literal(lang, kv.Value)}")) + "]",
        "node" => "[" + string.Join(", ", map.Select(kv => $"[{Literal(lang, kv.Key)}, {Literal(lang, kv.Value)}]")) + "]",
        "python" => "{" + string.Join(", ", map.Select(kv => $"{Literal(lang, kv.Key)}: {Literal(lang, kv.Value)}")) + "}",
        _ => "new Dictionary<string, string>(StringComparer.Ordinal) { "
             + string.Join(", ", map.Select(kv => $"[{Literal(lang, kv.Key)}] = {Literal(lang, kv.Value)}")) + " }",
    };
}
