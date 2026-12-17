using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CoreApi.Services;

/// <summary>Tiện ích xử lý chữ tiếng Việt dùng chung cho tìm kiếm và phân loại.</summary>
public static class TextTools
{
    // Từ (âm tiết) quá phổ biến, bỏ khỏi truy vấn FTS để không khớp tràn lan.
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        // tiếng Việt (đã bỏ dấu)
        "la","cua","co","khong","gi","nao","bao","nhieu","nhu","the","cho","toi","minh","ban","va","cac",
        "nhung","duoc","voi","thi","may","o","dau","khi","a","vay","hoi","muon","biet","ve","em","anh","chi",
        "oi","nhe","a","u","giup","lam","sao","de","tu","trong","tren","mot","nay","do","ai","ra","vao","neu",
        "hay","hoac","da","se","dang","con","cung","rat","qua","nhe","xin","vui","long","duoc","phai","bang",
        // tiếng Anh
        "the","a","an","is","are","what","how","which","who","when","where","why","do","does","of","to","in",
        "for","on","at","and","or","my","your","i","you","can","please","tell","me","about","with","it","be",
        // từ chung chung trong công ty (tên phòng, "nhân viên", "công ty", "khách hàng"): có mặt ở gần như mọi
        // tài liệu nên không giúp tìm, còn làm câu hỏi "ăn theo" sai tài liệu. Việc phân loại phòng ban (BR01)
        // dùng bộ gợi ý riêng trong QuestionAnalyzer nên không bị ảnh hưởng.
        "phong","nhan","su","vien","cong","ty","kinh","doanh","ky","thuat","khach","hang","company","staff",
    };

    /// <summary>Bỏ dấu + chữ thường, khớp với f_unaccent(lower(...)) bên PostgreSQL.</summary>
    public static string Normalize(string text)
    {
        var lower = text.ToLowerInvariant().Replace('đ', 'd');
        var decomposed = lower.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Tách từ khóa: chỉ giữ [a-z0-9], bỏ stopword, bỏ trùng. An toàn để ghép vào tsquery.</summary>
    public static List<string> Keywords(string text)
    {
        var norm = Normalize(text);
        var result = new List<string>();
        foreach (Match m in Regex.Matches(norm, "[a-z0-9]+"))
        {
            var w = m.Value;
            if (w.Length < 2 && !char.IsDigit(w[0])) continue;
            if (StopWords.Contains(w)) continue;
            if (!result.Contains(w)) result.Add(w);
        }
        return result;
    }

    private static readonly Regex VietnameseChars = new("[àáạảãâầấậẩẫăằắặẳẵèéẹẻẽêềếệểễìíịỉĩòóọỏõôồốộổỗơờớợởỡùúụủũưừứựửữỳýỵỷỹđ]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Nhận diện ngôn ngữ đơn giản khi không có Gemini: có dấu tiếng Việt => vi, còn lại => en.</summary>
    public static string DetectLanguage(string text) =>
        VietnameseChars.IsMatch(text) ? "vi" : (Regex.IsMatch(text, "[a-zA-Z]") ? "en" : "vi");
}

/// <summary>
/// BR09: che email, số điện thoại, chuỗi giống token trước khi gửi câu hỏi ra dịch vụ AI nước ngoài.
/// </summary>
public static class PiiRedactor
{
    private static readonly Regex Email = new(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.Compiled);
    // Số điện thoại VN/quốc tế: 9–12 chữ số, có thể có +84, dấu cách, chấm, gạch
    private static readonly Regex Phone = new(@"(?<!\w)(\+?84|0)[\s.\-]?\d{2,3}[\s.\-]?\d{3}[\s.\-]?\d{3,4}(?!\w)", RegexOptions.Compiled);
    // Chuỗi JWT (3 khúc base64url) hoặc chuỗi bí mật dài
    private static readonly Regex Jwt = new(@"eyJ[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+", RegexOptions.Compiled);

    public static string Redact(string text)
    {
        var s = Jwt.Replace(text, "[token]");
        s = Email.Replace(s, "[email]");
        s = Phone.Replace(s, "[số điện thoại]");
        return s;
    }
}
