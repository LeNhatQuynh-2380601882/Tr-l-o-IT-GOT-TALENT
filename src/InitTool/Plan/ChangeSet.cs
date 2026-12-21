namespace InitTool.Plan;

/// <summary>Mot file se duoc tao (OldContent = null) hoac sua. AiWritten: noi dung co gia tri do AI de xuat.</summary>
public sealed record FileChange(string RelPath, string? OldContent, string NewContent, bool AiWritten);

/// <summary>
/// Ket qua lap thay doi, chua ghi gi xuong dia. SiteKey la khoa ky rieng cua website (chi nam trong file khoa).
/// ManualNotes: viec nguoi dung phai lam tay (vi du them dong dang ky route) ma CLI se in ra.
/// </summary>
public sealed record ChangeSet(IReadOnlyList<FileChange> Files, IReadOnlyList<string> GitignoreLines, string SiteKey)
{
    public IReadOnlyList<string> ManualNotes { get; init; } = Array.Empty<string>();
}
