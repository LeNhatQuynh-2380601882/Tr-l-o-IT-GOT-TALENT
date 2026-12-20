namespace InitTool.Detect;

public enum Confidence { Thap, TrungBinh, Cao }

public sealed record Registration(string File, string InsertAfterRegex, string Line);

public sealed record DetectionResult(
    string ProfileName,
    string Language,
    Confidence Confidence,
    string? LayoutFile,
    string? UserIdExpr,
    string? RoleExpr,
    string? DepartmentExpr,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> DepartmentValues,
    string EndpointPath,
    string EndpointUrl,
    string TemplateName,
    Registration? Registration,
    string? AiWrittenEndpoint,
    IReadOnlyList<string> Notes);
