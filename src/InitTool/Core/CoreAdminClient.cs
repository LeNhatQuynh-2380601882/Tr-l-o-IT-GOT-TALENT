using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;

namespace InitTool.Core;

/// <summary>
/// Goi API quan tri cua loi bang token admin ky bang khoa chinh (khong co kid). Khoa chinh va token chi nam trong bo nho,
/// khong bao gio dua vao thong bao loi. Chi AdminLink co chu y tra token ra ngoai (link /ai-admin).
/// </summary>
public sealed class CoreAdminClient(HttpClient http, string coreUrl, string mainKey, string issuer, string audience)
{
    public static readonly TimeSpan ApiTokenLife = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan DefaultLinkLife = TimeSpan.FromHours(8);

    private readonly string _coreUrl = coreUrl.TrimEnd('/');

    public async Task<bool> IsUpAsync(CancellationToken ct)
    {
        try
        {
            using var resp = await http.GetAsync(_coreUrl + "/api/health", ct);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>
    /// Tao tung phong ban; phong ban da co (409, hoac 400 co thong bao trung) coi nhu thanh cong.
    /// Tra ve ma cac phong ban DA CO tu truoc (dung chung voi web demo/website khac) de CLI canh bao.
    /// </summary>
    public async Task<IReadOnlyList<string>> EnsureDepartmentsAsync(IEnumerable<(string Code, string Name)> deps, CancellationToken ct)
    {
        var existing = new List<string>();
        foreach (var (code, name) in deps)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, _coreUrl + "/api/admin/departments")
            {
                Content = JsonContent.Create(new { code, name }),
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AdminToken(ApiTokenLife));

            using var resp = await http.SendAsync(req, ct);
            if (resp.IsSuccessStatusCode) continue;
            if (resp.StatusCode == HttpStatusCode.Conflict
                || (resp.StatusCode == HttpStatusCode.BadRequest && IsDuplicateMessage(await resp.Content.ReadAsStringAsync(ct))))
            {
                existing.Add(code);
                continue;
            }

            throw new InvalidOperationException(
                $"Loi tao phong ban '{code}': loi tra ve ma {(int)resp.StatusCode}"
                + (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    ? " (kiem tra JWT_SIGNING_KEY trong .env co khop voi loi dang chay)."
                    : "."));
        }
        return existing;
    }

    /// <summary>Link vao /ai-admin co token admin trong phan #fragment (khong gui len may chu). Token song `life`.</summary>
    public string AdminLink(TimeSpan life) => $"{_coreUrl}/ai-admin/index.html#token={AdminToken(life)}";

    private string AdminToken(TimeSpan life)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var payload = new Dictionary<string, object>
        {
            ["sub"] = "init-tool",
            ["role"] = "admin",
            ["iss"] = issuer,
            ["aud"] = audience,
            ["iat"] = now,
            ["nbf"] = now,
            ["exp"] = now + (long)life.TotalSeconds,
        };
        return JwtMini.Sign(payload, mainKey, null);
    }

    private static bool IsDuplicateMessage(string body)
    {
        // loi tra ve dang {"error":"..."} va tieng Viet bi escape \uXXXX: doc bang JSON de ra dung chu
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == System.Text.Json.JsonValueKind.String)
                body = e.GetString() ?? "";
        }
        catch (System.Text.Json.JsonException) { }

        var folded = Fold(body);
        return folded.Contains("da co") || folded.Contains("da ton tai") || folded.Contains("already exist") || folded.Contains("duplicate");
    }

    /// <summary>Chu thuong, bo dau tieng Viet de so khop thong diep.</summary>
    private static string Fold(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            sb.Append(c == 'đ' || c == 'Đ' ? 'd' : char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }
}
