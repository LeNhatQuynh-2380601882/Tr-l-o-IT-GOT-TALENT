namespace InitTool.Profiles;

/// <summary>Ho so nhan dien mot loai website (nap tu YAML, khoa dang snake_case).</summary>
public sealed class Profile
{
    public string Ten { get; set; } = "";
    public string MoTa { get; set; } = "";
    /// <summary>php | csharp | node | python</summary>
    public string NgonNgu { get; set; } = "";
    public NhanDienSpec NhanDien { get; set; } = new();
    public GanChatSpec GanChat { get; set; } = new();
    public NguoiDungSpec NguoiDung { get; set; } = new();
    public List<VaiTroNguonSpec> VaiTroNguon { get; set; } = new();
    public EndpointSpec Endpoint { get; set; } = new();
    public DangKySpec? DangKy { get; set; }
}

/// <summary>File (glob) chon file ung vien; NoiDung (regex) phai khop noi dung it nhat mot file do.</summary>
public sealed class NhanDienSpec
{
    public List<string> File { get; set; } = new();
    public List<string> NoiDung { get; set; } = new();
}

public sealed class GanChatSpec
{
    public List<string> FileUngVien { get; set; } = new();
    public string ViTri { get; set; } = "truoc </body>";
}

/// <summary>Regex, nhom 1 = bieu thuc lay gia tri, dung nguyen van trong ma sinh ra.</summary>
public sealed class NguoiDungSpec
{
    public List<string> Ma { get; set; } = new();
    public List<string> VaiTro { get; set; } = new();
    public List<string> PhongBan { get; set; } = new();
    /// <summary>Bieu thuc mac dinh khi regex khong tim thay trong ma nguon.</summary>
    public MacDinhSpec MacDinh { get; set; } = new();
}

/// <summary>Regex, nhom 1 = danh sach gia tri vai tro (vi du noi dung trong ENUM(...)).</summary>
public sealed class VaiTroNguonSpec
{
    public string File { get; set; } = "";
    public string Regex { get; set; } = "";
}

public sealed class EndpointSpec
{
    public string Dich { get; set; } = "";
    public string Mau { get; set; } = "";
    public string Url { get; set; } = "";
}

public sealed class DangKySpec
{
    public string File { get; set; } = "";
    public string ChenSau { get; set; } = "";
    public string Dong { get; set; } = "";
}

public sealed class MacDinhSpec
{
    public string? Ma { get; set; }
    public string? VaiTro { get; set; }
    public string? PhongBan { get; set; }
}
