namespace CoreApi.Services;

/// <summary>Vi phạm quy tắc nghiệp vụ => HTTP 400 (ví dụ từ chối không có lý do).</summary>
public class DocumentRuleException : Exception
{
    public string? Rule { get; }
    public DocumentRuleException(string message, string? rule = null) : base(message) => Rule = rule;
}

/// <summary>Không đủ quyền theo BR => HTTP 403.</summary>
public class ForbiddenRuleException : Exception
{
    public string Rule { get; }
    public ForbiddenRuleException(string rule, string message) : base(message) => Rule = rule;
}

/// <summary>Không tìm thấy (hoặc không được phép biết là có) => HTTP 404.</summary>
public class NotFoundException : Exception
{
    public NotFoundException(string message) : base(message) { }
}

/// <summary>Chuyển trạng thái không hợp lệ (vòng đời) hoặc xung đột => HTTP 409.</summary>
public class InvalidTransitionException : Exception
{
    public InvalidTransitionException(string message) : base(message) { }
}

/// <summary>BR13: trợ lý chưa được bật => HTTP 503.</summary>
public class AssistantDisabledException : Exception
{
    public AssistantDisabledException() : base("Trợ lý AI chưa được bật. Quản trị cần chạy tự kiểm tra (0 lần lộ dữ liệu) rồi bật.") { }
}
