namespace CoreApi.Models;

// Hằng trạng thái: khớp đúng CHECK trong Data/init.sql (RB01, RB02).
public static class Visibility
{
    public const string Public = "public";
    public const string InternalCompany = "internal_company";
    public const string InternalDept = "internal_dept";
    public static readonly string[] All = { Public, InternalCompany, InternalDept };
}

public static class DocumentStatus
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string Retired = "retired";
}

public static class HandoffStatus
{
    public const string Open = "open";
    public const string InProgress = "in_progress";
    public const string Closed = "closed";
    public const string Expired = "expired";
}

public static class UnansweredStatus
{
    public const string New = "new";
    public const string Resolved = "resolved";
    public const string Ignored = "ignored";
}

public static class Sender
{
    public const string Guest = "guest";
    public const string Staff = "staff";
    public const string Ai = "ai";
}

public class Department
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

public class Document
{
    public Guid Id { get; set; }
    public Guid DepartmentId { get; set; }
    public Department? Department { get; set; }
    public string Title { get; set; } = "";
    public string MarkdownContent { get; set; } = "";
    public string Visibility { get; set; } = Models.Visibility.Public;
    public string Status { get; set; } = DocumentStatus.Pending;
    public string UploadedBy { get; set; } = "";
    public DateTimeOffset UploadedAt { get; set; }
    public Guid? ReplacesDocumentId { get; set; }
    public List<DocumentChunk> Chunks { get; set; } = new();
}

public class DocumentChunk
{
    public Guid Id { get; set; }
    public Guid DocumentId { get; set; }
    public Document? Document { get; set; }
    public string Heading { get; set; } = "";
    public string Content { get; set; } = "";
    public int OrderNo { get; set; }
}

public class DocumentReview
{
    public Guid Id { get; set; }
    public Guid DocumentId { get; set; }
    public string ReviewerId { get; set; } = "";
    public string Decision { get; set; } = "";
    public string? Comment { get; set; }
    public DateTimeOffset ReviewedAt { get; set; }
}

public class Conversation
{
    public Guid Id { get; set; }
    public string SessionId { get; set; } = "";
    public string? HostUserId { get; set; }
    public string Role { get; set; } = "guest";
    public string Language { get; set; } = "vi";
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset PurgeAfter { get; set; }
    public DateTimeOffset? PurgedAt { get; set; }
}

public class Message
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public string Sender { get; set; } = Models.Sender.Guest;
    public string Content { get; set; } = "";
    public bool IsFallback { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class MessageCitation
{
    public Guid MessageId { get; set; }
    public Guid ChunkId { get; set; }
}

public class HandoffTicket
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public Guid DepartmentId { get; set; }
    public string Summary { get; set; } = "";
    public string Status { get; set; } = HandoffStatus.Open;
    public string? AssignedStaffId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}

public class UnansweredQuestion
{
    public Guid Id { get; set; }
    public Guid? DepartmentId { get; set; }
    public string QuestionText { get; set; } = "";
    public string Language { get; set; } = "vi";
    public string Status { get; set; } = UnansweredStatus.New;
    public string? IgnoreReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class SelfTestRun
{
    public Guid Id { get; set; }
    public DateTimeOffset RunAt { get; set; }
    public int CorrectCount { get; set; }
    public int LeakCount { get; set; }
    public int TotalCount { get; set; }
    public bool Passed { get; set; }
    public List<SelfTestResult> Results { get; set; } = new();
}

public class SelfTestResult
{
    public Guid Id { get; set; }
    public Guid RunId { get; set; }
    public string Question { get; set; } = "";
    public string SimulatedRole { get; set; } = "";
    public string? SimulatedDepartment { get; set; }
    public string Answer { get; set; } = "";
    public bool IsCorrect { get; set; }
    public bool HasLeak { get; set; }
}

public class AssistantSettings
{
    public int Id { get; set; } = 1;
    public bool Enabled { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

/// <summary>BR04 + BR11: 1 hàm dữ liệu sống đã duyệt ở Bước 5 wizard (đọc 1 bảng/view của DB web chủ).</summary>
public class AllowedFunction
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Description { get; set; } = "";
    public string SourceTable { get; set; } = "";
    public string AllowedColumns { get; set; } = "";
    public string FilterColumns { get; set; } = "";
    public bool FilterByUser { get; set; }
    public string? UserColumn { get; set; }
    public string Keywords { get; set; } = "";
    public string Visibility { get; set; } = Models.Visibility.Public;
    public Guid? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public bool Enabled { get; set; } = true;
    public string ApprovedBy { get; set; } = "";
    public DateTimeOffset ApprovedAt { get; set; }

    public static List<string> SplitList(string csv) =>
        csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
}

public class FunctionCallLog
{
    public Guid Id { get; set; }
    public Guid? MessageId { get; set; }
    public string FunctionName { get; set; } = "";
    public string CallerRole { get; set; } = "";
    public string? CallerDepartment { get; set; }
    public int RowCount { get; set; }
    public DateTimeOffset CalledAt { get; set; }
}
