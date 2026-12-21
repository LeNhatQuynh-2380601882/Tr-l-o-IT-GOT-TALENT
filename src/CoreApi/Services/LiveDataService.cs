using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CoreApi.Auth;
using CoreApi.Data;
using CoreApi.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CoreApi.Services;

public sealed record HostColumn(string Name, string DataType, bool IsSensitive);
public sealed record HostTable(string Name, IReadOnlyList<HostColumn> Columns);

public sealed record LiveDataResult(
    string FunctionName, string DisplayName, IReadOnlyList<string> Columns,
    IReadOnlyList<Dictionary<string, string?>> Rows, DateTimeOffset ReadAt);

/// <summary>Hàm dữ liệu sống mà NGƯỜI ĐANG HỎI được gọi (đã lọc quyền). Dùng để khai báo tool cho Gemini.</summary>
public sealed record CallableFunction(string Name, string DisplayName, string Description,
    IReadOnlyList<string> FilterColumns, IReadOnlyList<string> Keywords, bool FilterByUser);

/// <summary>
/// BR04 + BR11: đọc dữ liệu sống từ DB web chủ.
///  - Chỉ hàm có trong whitelist allowed_functions (enabled) mới gọi được.
///  - Quyền gọi hàm theo 3 mức hiển thị giống tài liệu (khách chỉ hàm public), lấy từ token.
///  - Hàm "của tôi": cột người dùng = sub trong token, KHÔNG BAO GIỜ lấy từ câu hỏi / tham số AI.
///  - SQL dựng từ định danh đã kiểm tra (regex + có trong whitelist), giá trị luôn là tham số.
///  - Chạy trong giao dịch READ ONLY, có statement_timeout, tối đa MaxRows dòng,
///    bằng tài khoản DB chỉ đọc (HOST_DB_CONNECTION). 3 lớp chặn ghi.
/// </summary>
public sealed class LiveDataService
{
    public const int MaxRows = 20;
    private static readonly Regex Identifier = new("^[a-z_][a-z0-9_]{0,62}$", RegexOptions.Compiled);
    private static readonly Regex FunctionName = new("^[a-z][a-z0-9_]{2,63}$", RegexOptions.Compiled);

    // BR04: cột có tên giống dữ liệu nhạy cảm => ẩn mặc định, muốn đưa vào whitelist phải xác nhận riêng
    private static readonly Regex SensitiveName = new(
        "(mat_?khau|password|passwd|pass_?hash|_hash$|^hash|token|secret|api_?key|so_?dien_?thoai|phone|sdt|mobile|email|" +
        "cmnd|cccd|can_?cuoc|passport|ho_?chieu|luong|salary|thu_?nhap|dia_?chi|address|ngan_?hang|bank|so_?tai_?khoan|stk|card|the_?tin_?dung)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly AppDbContext _db;
    private readonly CoreOptions _options;
    private readonly TimeProvider _clock;

    public LiveDataService(AppDbContext db, CoreOptions options, TimeProvider clock)
    {
        _db = db;
        _options = options;
        _clock = clock;
    }

    public bool IsConfigured => _options.LiveDataEnabled;

    public static bool IsSensitiveColumn(string column) => SensitiveName.IsMatch(column);

    // ===================== Quyền =====================

    /// <summary>
    /// Kiểm tra độc lập (self-test dùng lại): người dùng có được gọi hàm này không.
    /// Cùng quy tắc với tài liệu: public cho mọi người; nội bộ chỉ nhân viên/trưởng phòng (admin không, Q3).
    /// </summary>
    public static bool IsAllowed(UserContext user, bool enabled, string visibility, string? departmentCode, bool filterByUser)
    {
        if (!enabled) return false;
        if (filterByUser && string.IsNullOrEmpty(user.UserId)) return false;   // "của tôi" cần biết tôi là ai (từ token)
        // "của tôi" lọc theo người dùng của DB web demo; người của website gắn bằng init không phải người đó
        if (filterByUser && user.IsSiteUser) return false;
        if (visibility == Visibility.Public) return true;
        if (!user.IsDepartmentMember) return false;
        if (visibility == Visibility.InternalCompany) return true;
        return visibility == Visibility.InternalDept && departmentCode == user.DepartmentCode;
    }

    /// <summary>Danh sách hàm người dùng được gọi. Không cấu hình DB web chủ => rỗng.</summary>
    public async Task<List<CallableFunction>> ListCallableAsync(UserContext user, CancellationToken ct)
    {
        if (!IsConfigured) return new List<CallableFunction>();
        var fns = await _db.AllowedFunctions.AsNoTracking().Include(f => f.Department)
            .Where(f => f.Enabled).OrderBy(f => f.Name).ToListAsync(ct);
        return fns
            .Where(f => IsAllowed(user, f.Enabled, f.Visibility, f.Department?.Code, f.FilterByUser))
            .Select(f => new CallableFunction(f.Name, f.DisplayName, f.Description,
                AllowedFunction.SplitList(f.FilterColumns), AllowedFunction.SplitList(f.Keywords), f.FilterByUser))
            .ToList();
    }

    // ===================== Gọi hàm =====================

    /// <summary>
    /// Gọi 1 hàm trong whitelist. args chỉ được chứa các cột lọc đã duyệt; khóa lạ bị bỏ qua.
    /// Không ghi DB lõi (ChatService ghi nhật ký sau khi lưu tin nhắn).
    /// </summary>
    public async Task<LiveDataResult> CallAsync(UserContext user, string functionName, JsonObject? args, CancellationToken ct)
    {
        if (!IsConfigured) throw new DocumentRuleException("Chưa cấu hình DB web chủ (HOST_DB_CONNECTION).", "BR04");
        var fn = await _db.AllowedFunctions.AsNoTracking().Include(f => f.Department)
            .FirstOrDefaultAsync(f => f.Name == functionName, ct);
        // BR11: hàm không có trong whitelist / đã tắt => coi như không tồn tại
        if (fn is null || !fn.Enabled) throw new ForbiddenRuleException("BR11", "Hàm không nằm trong danh sách được duyệt.");
        if (!IsAllowed(user, fn.Enabled, fn.Visibility, fn.Department?.Code, fn.FilterByUser))
            throw new ForbiddenRuleException("BR02", "Bạn không có quyền xem dữ liệu này.");

        // Kiểm tra lại định danh lúc chạy (phòng dòng whitelist bị sửa tay trong DB)
        var columns = AllowedFunction.SplitList(fn.AllowedColumns);
        var filterCols = AllowedFunction.SplitList(fn.FilterColumns);
        if (!Identifier.IsMatch(fn.SourceTable) || columns.Count == 0 || columns.Any(c => !Identifier.IsMatch(c)) ||
            filterCols.Any(c => !Identifier.IsMatch(c) || !columns.Contains(c)) ||
            (fn.UserColumn is not null && !Identifier.IsMatch(fn.UserColumn)))
            throw new ForbiddenRuleException("BR11", "Cấu hình hàm không hợp lệ, đã chặn.");

        var sql = new StringBuilder("SELECT ")
            .Append(string.Join(", ", columns.Select(Quote)))
            .Append(" FROM ").Append(Quote(fn.SourceTable)).Append(" WHERE TRUE");
        var parameters = new List<NpgsqlParameter>();

        // BR11: lọc "của tôi" theo sub trong token
        if (fn.FilterByUser)
        {
            sql.Append(" AND ").Append(Quote(fn.UserColumn!)).Append("::text = @p_user");
            parameters.Add(new NpgsqlParameter("p_user", user.UserId!));
        }

        // Tham số do AI/câu hỏi đưa vào: chỉ cột lọc đã duyệt, so khớp chứa chuỗi, luôn là tham số
        if (args is not null)
        {
            var i = 0;
            foreach (var (key, value) in args)
            {
                if (!filterCols.Contains(key)) continue;
                var text = value?.ToString()?.Trim();
                if (string.IsNullOrEmpty(text)) continue;
                if (text.Length > 100) text = text[..100];
                var p = $"p_{i++}";
                sql.Append(" AND ").Append(Quote(key)).Append("::text ILIKE @").Append(p);
                parameters.Add(new NpgsqlParameter(p, "%" + EscapeLike(text) + "%"));
            }
        }
        sql.Append(" LIMIT ").Append(MaxRows);

        var rows = new List<Dictionary<string, string?>>();
        await using var conn = new NpgsqlConnection(_options.HostDbConnection);
        await conn.OpenAsync(ct);
        // Lớp chặn ghi thứ 2: giao dịch chỉ đọc + giới hạn thời gian (lớp 1 là GRANT SELECT của tài khoản DB)
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using (var guard = new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = 3000;", conn, tx))
            await guard.ExecuteNonQueryAsync(ct);
        await using (var cmd = new NpgsqlCommand(sql.ToString(), conn, tx))
        {
            cmd.Parameters.AddRange(parameters.ToArray());
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var row = new Dictionary<string, string?>();
                for (var c = 0; c < reader.FieldCount; c++)
                    row[reader.GetName(c)] = reader.IsDBNull(c) ? null : Format(reader.GetValue(c));
                rows.Add(row);
            }
        }
        await tx.RollbackAsync(ct);   // không có gì để lưu
        return new LiveDataResult(fn.Name, fn.DisplayName, columns, rows, _clock.GetUtcNow());
    }

    /// <summary>
    /// Chế độ offline (không Gemini): chọn hàm khớp từ khóa nhất trong các hàm NGƯỜI DÙNG ĐƯỢC GỌI.
    /// Cần khớp trọn ít nhất 1 cụm từ khóa (bỏ dấu, nguyên từ) để tránh gọi nhầm.
    /// </summary>
    public static CallableFunction? MatchOffline(string question, IReadOnlyList<CallableFunction> callable)
    {
        var norm = " " + string.Join(' ', Regex.Matches(TextTools.Normalize(question), "[a-z0-9]+").Select(m => m.Value)) + " ";
        CallableFunction? best = null;
        var bestScore = 0;
        foreach (var f in callable)
        {
            var score = 0;
            foreach (var k in f.Keywords)
            {
                var kw = string.Join(' ', Regex.Matches(TextTools.Normalize(k), "[a-z0-9]+").Select(m => m.Value));
                if (kw.Length > 0 && norm.Contains(" " + kw + " ")) score += kw.Split(' ').Length;
            }
            if (score > bestScore) { bestScore = score; best = f; }
        }
        return best;
    }

    /// <summary>Định dạng kết quả thành văn bản (chế độ offline + gửi cho Gemini dưới dạng functionResponse).</summary>
    public static string ToText(LiveDataResult r, string language)
    {
        if (r.Rows.Count == 0)
            return language == "vi" ? "Không có bản ghi nào phù hợp." : "No matching records.";
        var sb = new StringBuilder();
        foreach (var row in r.Rows)
            sb.AppendLine("- " + string.Join("; ", r.Columns.Select(c => $"{c}: {row.GetValueOrDefault(c) ?? "–"}")));
        if (r.Rows.Count >= MaxRows)
            sb.AppendLine(language == "vi" ? $"(chỉ hiện {MaxRows} dòng đầu)" : $"(first {MaxRows} rows only)");
        return sb.ToString().TrimEnd();
    }

    public static JsonObject ToJson(LiveDataResult r)
    {
        var rows = new JsonArray();
        foreach (var row in r.Rows)
        {
            var o = new JsonObject();
            foreach (var (k, v) in row) o[k] = v;
            rows.Add(o);
        }
        return new JsonObject { ["row_count"] = r.Rows.Count, ["rows"] = rows };
    }

    // ===================== Lược đồ DB web chủ (Bước 5 wizard) =====================

    /// <summary>
    /// Bảng/cột mà TÀI KHOẢN CHỈ ĐỌC nhìn thấy (information_schema chỉ trả cột có quyền SELECT).
    /// Chỉ metadata, không đọc dòng dữ liệu nào.
    /// </summary>
    public async Task<List<HostTable>> ReadSchemaAsync(CancellationToken ct)
    {
        if (!IsConfigured) return new List<HostTable>();
        await using var conn = new NpgsqlConnection(_options.HostDbConnection);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT c.table_name, c.column_name, c.data_type
            FROM information_schema.columns c
            JOIN information_schema.tables t ON t.table_schema = c.table_schema AND t.table_name = c.table_name
            WHERE c.table_schema = 'public' AND t.table_type IN ('BASE TABLE', 'VIEW')
            ORDER BY c.table_name, c.ordinal_position
            """, conn);
        var map = new Dictionary<string, List<HostColumn>>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var table = reader.GetString(0);
            var col = reader.GetString(1);
            if (!Identifier.IsMatch(table) || !Identifier.IsMatch(col)) continue; // bỏ tên lạ (có dấu, chữ hoa…)
            if (!map.TryGetValue(table, out var list)) map[table] = list = new List<HostColumn>();
            list.Add(new HostColumn(col, reader.GetString(2), IsSensitiveColumn(col)));
        }
        return map.Select(kv => new HostTable(kv.Key, kv.Value)).ToList();
    }

    // ===================== Lưu whitelist (Bước 5) =====================

    public sealed record SaveFunctionRequest(
        string Name, string DisplayName, string Description, string SourceTable,
        List<string> AllowedColumns, List<string>? FilterColumns, string? UserColumn,
        List<string>? Keywords, string Visibility, string? DepartmentCode, bool ConfirmSensitive = false);

    /// <summary>Quản trị tích hợp thêm/sửa 1 hàm. Mọi bảng/cột phải có thật và tài khoản chỉ đọc nhìn thấy.</summary>
    public async Task<AllowedFunction> SaveAsync(UserContext admin, SaveFunctionRequest req, CancellationToken ct)
    {
        AssistantSwitch.RequireAdmin(admin);
        var schema = await ReadSchemaAsync(ct);
        var fn = ValidateAgainstSchema(req, schema, out var departmentCode);

        Guid? deptId = null;
        if (departmentCode is not null)
            deptId = await _db.Departments.Where(d => d.Code == departmentCode).Select(d => (Guid?)d.Id).FirstOrDefaultAsync(ct)
                     ?? throw new DocumentRuleException("Phòng ban không tồn tại.");

        var existing = await _db.AllowedFunctions.FirstOrDefaultAsync(f => f.Name == fn.Name, ct);
        var target = existing ?? new AllowedFunction { Id = Guid.NewGuid(), Name = fn.Name };
        target.DisplayName = fn.DisplayName;
        target.Description = fn.Description;
        target.SourceTable = fn.SourceTable;
        target.AllowedColumns = fn.AllowedColumns;
        target.FilterColumns = fn.FilterColumns;
        target.FilterByUser = fn.FilterByUser;
        target.UserColumn = fn.UserColumn;
        target.Keywords = fn.Keywords;
        target.Visibility = fn.Visibility;
        target.DepartmentId = deptId;
        target.Enabled = true;
        target.ApprovedBy = admin.UserId ?? "admin";
        target.ApprovedAt = _clock.GetUtcNow();
        if (existing is null) _db.AllowedFunctions.Add(target);
        await _db.SaveChangesAsync(ct);
        return target;
    }

    /// <summary>Kiểm tra yêu cầu so với lược đồ thật (tách riêng để seed và test dùng lại).</summary>
    public static AllowedFunction ValidateAgainstSchema(SaveFunctionRequest req, IReadOnlyList<HostTable> schema, out string? departmentCode)
    {
        var name = (req.Name ?? "").Trim();
        if (!FunctionName.IsMatch(name))
            throw new DocumentRuleException("Tên hàm chỉ gồm chữ thường không dấu, số, gạch dưới (3–64 ký tự).", "BR11");
        if (string.IsNullOrWhiteSpace(req.DisplayName) || string.IsNullOrWhiteSpace(req.Description))
            throw new DocumentRuleException("Cần tên hiển thị và mô tả để AI biết khi nào gọi hàm.", "BR11");
        var table = schema.FirstOrDefault(t => t.Name == req.SourceTable)
                    ?? throw new DocumentRuleException("Bảng không tồn tại hoặc tài khoản chỉ đọc không được xem.", "BR04");
        var known = table.Columns.ToDictionary(c => c.Name);

        var cols = (req.AllowedColumns ?? new List<string>()).Select(c => c.Trim()).Where(c => c.Length > 0).Distinct().ToList();
        if (cols.Count == 0) throw new DocumentRuleException("Chọn ít nhất 1 cột.", "BR04");
        var unknown = cols.Where(c => !known.ContainsKey(c)).ToList();
        if (unknown.Count > 0) throw new DocumentRuleException($"Cột không tồn tại: {string.Join(", ", unknown)}.", "BR04");
        var sensitive = cols.Where(c => known[c].IsSensitive).ToList();
        if (sensitive.Count > 0 && !req.ConfirmSensitive)
            throw new DocumentRuleException($"Cột nhạy cảm bị ẩn mặc định: {string.Join(", ", sensitive)}. Bỏ chọn hoặc xác nhận riêng.", "BR04");

        var filters = (req.FilterColumns ?? new List<string>()).Select(c => c.Trim()).Where(c => c.Length > 0).Distinct().ToList();
        if (filters.Any(f => !cols.Contains(f)))
            throw new DocumentRuleException("Cột lọc phải nằm trong các cột được đọc.", "BR11");

        var userCol = string.IsNullOrWhiteSpace(req.UserColumn) ? null : req.UserColumn.Trim();
        if (userCol is not null && !known.ContainsKey(userCol))
            throw new DocumentRuleException("Cột người dùng không tồn tại.", "BR11");
        if (userCol is not null && filters.Contains(userCol))
            throw new DocumentRuleException("Cột người dùng lấy từ token, không được cho AI lọc tự do.", "BR11");

        if (!Visibility.All.Contains(req.Visibility))
            throw new DocumentRuleException("Mức hiển thị không hợp lệ.");
        departmentCode = req.Visibility == Visibility.InternalDept ? req.DepartmentCode?.Trim() : null;
        if (req.Visibility == Visibility.InternalDept && string.IsNullOrEmpty(departmentCode))
            throw new DocumentRuleException("Hàm nội bộ phòng cần chọn phòng ban.");

        var keywords = (req.Keywords ?? new List<string>()).Select(k => k.Trim().Replace(",", " ")).Where(k => k.Length > 0).Distinct().ToList();
        return new AllowedFunction
        {
            Name = name, DisplayName = req.DisplayName.Trim(), Description = req.Description.Trim(),
            SourceTable = table.Name, AllowedColumns = string.Join(",", cols), FilterColumns = string.Join(",", filters),
            FilterByUser = userCol is not null, UserColumn = userCol, Keywords = string.Join(",", keywords),
            Visibility = req.Visibility,
        };
    }

    /// <summary>
    /// Demo: nạp whitelist mẫu (JSON) khi bảng còn trống. Vẫn kiểm tra từng hàm với lược đồ thật như Bước 5.
    /// Hàm không khớp lược đồ bị bỏ qua (trả về số hàm đã nạp).
    /// </summary>
    public async Task<int> SeedFromJsonAsync(string path, CancellationToken ct)
    {
        if (!IsConfigured || !File.Exists(path) || await _db.AllowedFunctions.AnyAsync(ct)) return 0;
        var items = System.Text.Json.JsonSerializer.Deserialize<List<SaveFunctionRequest>>(await File.ReadAllTextAsync(path, ct),
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
        var schema = await ReadSchemaAsync(ct);
        var depts = await _db.Departments.AsNoTracking().ToDictionaryAsync(d => d.Code, d => d.Id, ct);
        var n = 0;
        foreach (var req in items)
        {
            AllowedFunction fn;
            string? deptCode;
            try { fn = ValidateAgainstSchema(req, schema, out deptCode); }
            catch (DocumentRuleException) { continue; }
            if (deptCode is not null && !depts.ContainsKey(deptCode)) continue;
            fn.Id = Guid.NewGuid();
            fn.DepartmentId = deptCode is null ? null : depts[deptCode];
            fn.ApprovedBy = "seed";
            fn.ApprovedAt = _clock.GetUtcNow();
            _db.AllowedFunctions.Add(fn);
            n++;
        }
        await _db.SaveChangesAsync(ct);
        return n;
    }

    public async Task SetEnabledAsync(UserContext admin, Guid id, bool enabled, CancellationToken ct)
    {
        AssistantSwitch.RequireAdmin(admin);
        var fn = await _db.AllowedFunctions.FirstOrDefaultAsync(f => f.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy hàm.");
        fn.Enabled = enabled;
        await _db.SaveChangesAsync(ct);
    }

    public async Task<List<object>> ListForAdminAsync(UserContext admin, CancellationToken ct)
    {
        AssistantSwitch.RequireAdmin(admin);
        var fns = await _db.AllowedFunctions.AsNoTracking().Include(f => f.Department).OrderBy(f => f.Name).ToListAsync(ct);
        return fns.Select(f => (object)new
        {
            f.Id, f.Name, f.DisplayName, f.Description, f.SourceTable,
            allowedColumns = AllowedFunction.SplitList(f.AllowedColumns),
            filterColumns = AllowedFunction.SplitList(f.FilterColumns),
            f.FilterByUser, f.UserColumn, keywords = AllowedFunction.SplitList(f.Keywords),
            f.Visibility, departmentCode = f.Department?.Code, f.Enabled, f.ApprovedBy, f.ApprovedAt
        }).ToList();
    }

    // ===================== tiện ích =====================

    private static string Quote(string identifier) => "\"" + identifier + "\"";

    private static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static string Format(object v) => v switch
    {
        // Công ty demo ở Việt Nam: giờ hiển thị theo UTC+7
        DateTime { Kind: DateTimeKind.Utc } dt => new DateTimeOffset(dt).ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
        DateTime dt when dt.TimeOfDay == TimeSpan.Zero => dt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
        long or int or decimal => Convert.ToDecimal(v).ToString("#,0", CultureInfo.GetCultureInfo("vi-VN")),
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""
    };
}
