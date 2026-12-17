namespace CoreApi.Models;

public enum DocumentVisibility
{
    Public = 0,
    Internal = 1
}

public enum DocumentStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2
}

public record UserContext(
    string? UserId,
    string? DepartmentCode,
    string Role // "guest" | "staff" | "manager" | "admin"
)
{
    public bool IsGuest => string.IsNullOrWhiteSpace(UserId);
}

public class Department
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

public class KnowledgeDocument
{
    public Guid Id { get; set; }
    public Guid DepartmentId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string MarkdownContent { get; set; } = string.Empty;
    public DocumentVisibility Visibility { get; set; } = DocumentVisibility.Public;
    public DocumentStatus Status { get; set; } = DocumentStatus.Pending;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class UnansweredQuestion
{
    public Guid Id { get; set; }
    public string QuestionText { get; set; } = string.Empty;
    public string? PredictedDepartmentCode { get; set; }
    public string Language { get; set; } = "vi";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class HandoffTicket
{
    public Guid Id { get; set; }
    public string SessionId { get; set; } = string.Empty;
    public string DepartmentCode { get; set; } = string.Empty;
    public string ConversationSummary { get; set; } = string.Empty;
    public string Status { get; set; } = "open"; // open | assigned | closed
    public string? AssignedStaffId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
