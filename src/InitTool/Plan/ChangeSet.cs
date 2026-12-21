namespace InitTool.Plan;

/// <summary>Mot file se duoc tao (OldContent = null) hoac sua. AiWritten: noi dung co bieu thuc/duong dan do AI de xuat (AI khong viet code).</summary>
public sealed record FileChange(string RelPath, string? OldContent, string NewContent, bool AiWritten)
{
    // ToString sinh tu dong se in ca NewContent (co the chua khoa): chi in ten, co AI va do dai.
    private bool PrintMembers(System.Text.StringBuilder sb)
    {
        sb.Append($"RelPath = {RelPath}, AiWritten = {AiWritten}, NewLength = {NewContent.Length}");
        return true;
    }
}

/// <summary>
/// Ket qua lap thay doi, chua ghi gi xuong dia. SiteKey la khoa ky rieng cua website (chi nam trong file khoa).
/// ManualNotes: viec nguoi dung phai lam tay (vi du them dong dang ky route) ma CLI se in ra.
/// </summary>
public sealed record ChangeSet(IReadOnlyList<FileChange> Files, IReadOnlyList<string> GitignoreLines, string SiteKey)
{
    public IReadOnlyList<string> ManualNotes { get; init; } = Array.Empty<string>();

    // ToString sinh tu dong se in SiteKey: che khoa, chi in so luong.
    private bool PrintMembers(System.Text.StringBuilder sb)
    {
        sb.Append($"Files = {Files.Count}, GitignoreLines = {GitignoreLines.Count}, SiteKey = ****, ManualNotes = {ManualNotes.Count}");
        return true;
    }
}
