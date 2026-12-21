using System.Text.Json.Nodes;
using CoreApi.Data;
using Microsoft.EntityFrameworkCore;

namespace CoreApi.Services;

/// <summary>Kết quả phân tích câu hỏi. KHÔNG chứa bất cứ thông tin quyền nào (BR01).</summary>
public sealed record QuestionAnalysis(string Language, string? DepartmentCode, IReadOnlyList<string> KeywordsVi);

/// <summary>
/// BR01: câu hỏi chỉ dùng để phân loại phòng ban/chủ đề + ngôn ngữ + từ khóa tìm kiếm.
/// Kết quả không bao giờ được dùng làm điều kiện cấp quyền (DocumentSearchService chỉ dùng để xếp hạng).
/// Có Gemini: câu hỏi tiếng nước ngoài được chuyển thành từ khóa tiếng Việt. Không có: dùng từ khóa gốc.
/// </summary>
public sealed class QuestionAnalyzer
{
    private readonly AppDbContext _db;
    private readonly IAiClient _ai;

    // Từ khóa gợi ý phòng ban khi không có AI (đã bỏ dấu)
    private static readonly Dictionary<string, string[]> DeptHints = new()
    {
        ["kinh-doanh"] = new[] { "kinh doanh", "gia", "bao gia", "chiet khau", "hop dong", "khach hang", "goi", "dich vu", "price", "discount", "contract", "sale" },
        ["nhan-su"] = new[] { "nhan su", "thai san", "bao hiem", "che do", "luong", "thuong", "nghi phep", "tuyen dung", "phong van", "gio lam", "salary", "leave", "hiring", "recruit", "working hours" },
        ["ky-thuat"] = new[] { "ky thuat", "dang nhap", "mat khau", "loi", "may chu", "server", "vpn", "bao mat", "login", "password", "error", "bug" },
    };

    public QuestionAnalyzer(AppDbContext db, IAiClient ai)
    {
        _db = db;
        _ai = ai;
    }

    public async Task<QuestionAnalysis> AnalyzeAsync(string question, CancellationToken ct)
    {
        var local = AnalyzeLocally(question);
        if (!_ai.IsEnabled) return local;

        var departments = await _db.Departments.AsNoTracking()
            .Select(d => d.Code + " (" + d.Name + ")").ToListAsync(ct);

        // BR09: chỉ gửi câu hỏi đã che PII + danh sách mã phòng ban (không nhạy cảm)
        var system = """
            Bạn phân loại câu hỏi gửi tới trợ lý của một công ty. Chỉ trả về JSON:
            {"language":"mã ISO 639-1 của câu hỏi","department":"mã phòng ban hoặc unknown","keywords_vi":["3-8 từ khóa tiếng Việt CÓ DẤU để tìm trong tài liệu"]}
            Không trả lời câu hỏi. Không suy đoán quyền của người hỏi.
            """;
        var prompt = $"Danh sách phòng ban: {string.Join(", ", departments)}\nCâu hỏi: {PiiRedactor.Redact(question)}";
        var json = await _ai.GenerateJsonAsync(system, prompt, ct);
        if (json is null) return local;

        var lang = json["language"]?.GetValue<string>()?.Trim().ToLowerInvariant();
        var dept = json["department"]?.GetValue<string>()?.Trim();
        var keywords = (json["keywords_vi"] as JsonArray)?
            .Select(k => k?.GetValue<string>() ?? "")
            .Where(k => k.Length > 0).ToList() ?? new List<string>();

        var deptCodes = await _db.Departments.AsNoTracking().Select(d => d.Code).ToListAsync(ct);
        var language = string.IsNullOrEmpty(lang) || lang.Length > 8 ? local.Language : lang;
        // Câu tiếng Việt: gộp từ khóa AI + từ khóa gốc (phòng AI trả thiếu).
        // Câu tiếng nước ngoài: chỉ dùng từ khóa tiếng Việt do AI chuyển (từ gốc không có trong tài liệu).
        // Có từ khóa AI thì dùng từ khóa AI (đã chọn lọc, đã chuyển sang tiếng Việt nếu hỏi bằng tiếng nước ngoài);
        // AI không trả từ khóa thì dùng từ khóa tách tại chỗ.
        var finalKeywords = keywords.Count > 0 ? keywords : local.KeywordsVi.ToList();
        return new QuestionAnalysis(
            language,
            dept is not null && deptCodes.Contains(dept) ? dept : local.DepartmentCode,
            finalKeywords);
    }

    public static QuestionAnalysis AnalyzeLocally(string question)
    {
        // So khớp theo nguyên từ (có khoảng trắng 2 đầu) để "loi" không khớp nhầm trong từ khác
        var norm = " " + string.Join(' ', System.Text.RegularExpressions.Regex.Matches(TextTools.Normalize(question), "[a-z0-9]+").Select(m => m.Value)) + " ";
        string? dept = null;
        var best = 0;
        foreach (var (code, hints) in DeptHints)
        {
            var score = hints.Count(h => norm.Contains(" " + h + " "));
            if (score > best) { best = score; dept = code; }
        }
        // BR09: từ khóa tách từ câu đã che email/sđt/token => dữ liệu cá nhân không đi vào truy vấn
        var redacted = System.Text.RegularExpressions.Regex.Replace(PiiRedactor.Redact(question), @"\[[^\]]*\]", " ");
        return new QuestionAnalysis(TextTools.DetectLanguage(question), dept, TextTools.Keywords(redacted));
    }
}
