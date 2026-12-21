using System.Text.Encodings.Web;
using System.Text.Json;

namespace InitTool.Apply;

/// <summary>
/// Ghi lai nhung gi init da lam voi website, de go sach. Khong bao gio chua khoa (khoa chi nam trong file khoa, file nay thuoc Added).
/// Modified: file da co va bi sua (ban goc nam trong thu muc sao luu); Added: file moi; GitignoreAdded: dong da them vao .gitignore.
/// </summary>
public sealed record Manifest(
    string SiteId,
    string Origin,
    string CreatedUtc,
    IReadOnlyList<string> Modified,
    IReadOnlyList<string> Added,
    IReadOnlyList<string> GitignoreAdded,
    bool GitignoreCreated)
{
    /// <summary>Thu muc con do init tao (cha truoc, con sau) de go thi don luon.</summary>
    public IReadOnlyList<string> AddedDirs { get; init; } = Array.Empty<string>();

    /// <summary>SHA-256 (hex) noi dung ma init da ghi cho tung file Modified; go cai dat dung de biet nguoi dung co sua tiep khong.</summary>
    public IReadOnlyDictionary<string, string> ModifiedHashes { get; init; } = new Dictionary<string, string>();

    /// <summary>SHA-256 cua .gitignore sau khi init ghi; null neu init khong dong den .gitignore.</summary>
    public string? GitignoreHash { get; init; }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // giu nguyen tieng Viet
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static Manifest FromJson(string json)
        => JsonSerializer.Deserialize<Manifest>(json, Json) ?? throw new JsonException("manifest rong");
}
