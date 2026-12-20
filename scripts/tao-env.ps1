# ============================================================================
# tao-env.ps1 - start.bat và reset-du-lieu.bat gọi file này để chuẩn bị file .env
#
# Vì sao tách ra file riêng (sửa lỗi 20/12/2026):
#   Bản cũ viết lệnh PowerShell ngay trong start.bat và đặt tên hàm sinh khóa là R.
#   PowerShell có sẵn alias r = Invoke-History, alias được ưu tiên hơn function, nên
#   (R 48) báo lỗi "Cannot locate the history for Id 48": .env giữ nguyên giá trị mẫu
#   nhưng vẫn in "[OK] Da sinh ..." -> JWT_SIGNING_KEY mẫu, lõi AI từ chối khởi động.
#   Ở đây hàm có tên dài, không trùng alias nào; file .ps1 nhiều dòng dễ đọc, dễ sửa hơn.
#
# Việc làm:
#   1. Đọc .env bằng UTF-8 (giữ nguyên chú thích tiếng Việt, giữ kiểu xuống dòng).
#   2. JWT_SIGNING_KEY còn giá trị mẫu (change_this...) -> sinh khóa ngẫu nhiên 48 ký tự.
#      Đổi khóa này lúc nào cũng an toàn vì nó không lưu trong cơ sở dữ liệu.
#   3. POSTGRES_PASSWORD, HOST_DB_READONLY_PASSWORD còn giá trị mẫu:
#      - chỉ đổi khi có tham số -DuocDoiMatKhauDb (start.bat truyền khi .env vừa tạo mới,
#        reset-du-lieu.bat truyền sau khi đã xóa volume PostgreSQL);
#      - nếu không thì GIỮ NGUYÊN và cảnh báo, vì PostgreSQL đã khởi tạo bằng mật khẩu đó,
#        đổi trong .env sẽ làm lõi AI không đăng nhập được DB.
#   4. Thiếu dòng HOST_DB_READONLY_PASSWORD (.env tạo từ bản cũ) -> thêm vào.
#
# Chuỗi in ra màn hình để không dấu (tránh lỗi bảng mã trên Windows PowerShell 5.1).
# ============================================================================
param(
    [switch]$DuocDoiMatKhauDb
)

$ErrorActionPreference = 'Stop'

# Sinh chuỗi ngẫu nhiên bằng bộ sinh số ngẫu nhiên mật mã (không dùng Get-Random)
function TaoChuoiNgauNhien([int]$doDai) {
    $kyTu = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789'
    $rng = New-Object System.Security.Cryptography.RNGCryptoServiceProvider
    $bytes = New-Object byte[] $doDai
    $rng.GetBytes($bytes)
    $sb = New-Object System.Text.StringBuilder
    foreach ($b in $bytes) {
        [void]$sb.Append($kyTu[$b % $kyTu.Length])
    }
    return $sb.ToString()
}

try {
    # Thư mục gốc dự án = thư mục cha của scripts\
    $goc = Split-Path -Parent $PSScriptRoot
    $fileEnv = Join-Path $goc '.env'
    if (-not (Test-Path $fileEnv)) {
        Write-Host '[LOI] Khong thay file .env'
        exit 1
    }

    # UTF-8 không BOM: docker compose đọc tốt, chú thích tiếng Việt không bị đổi ký tự
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    $noiDung = [System.IO.File]::ReadAllText($fileEnv, $utf8)

    # Giữ kiểu xuống dòng sẵn có của file (CRLF trên Windows hoặc LF)
    $xuongDong = "`n"
    if ($noiDung.Contains("`r`n")) { $xuongDong = "`r`n" }
    $dong = @($noiDung -split "\r?\n")

    $daSua = $false
    $coDongReadonly = $false
    $canhBaoMatKhauMau = $false

    for ($i = 0; $i -lt $dong.Length; $i++) {
        $d = $dong[$i]

        if ($d -like 'JWT_SIGNING_KEY=change_this*') {
            $dong[$i] = 'JWT_SIGNING_KEY=' + (TaoChuoiNgauNhien 48)
            $daSua = $true
            Write-Host '[OK] Da sinh JWT_SIGNING_KEY ngau nhien'
            continue
        }

        if ($d -like 'HOST_DB_READONLY_PASSWORD=*') { $coDongReadonly = $true }

        if (($d -like 'POSTGRES_PASSWORD=change_this*') -or ($d -like 'HOST_DB_READONLY_PASSWORD=change_this*')) {
            $ten = $d.Split('=')[0]
            if ($DuocDoiMatKhauDb) {
                $dong[$i] = $ten + '=' + (TaoChuoiNgauNhien 24)
                $daSua = $true
                Write-Host ('[OK] Da sinh ' + $ten + ' ngau nhien')
            } else {
                $canhBaoMatKhauMau = $true
            }
        }
    }

    if (-not $coDongReadonly) {
        # .env tạo từ bản cũ chưa có mật khẩu tài khoản chỉ đọc
        $giaTri = 'change_this_readonly_password'
        if ($DuocDoiMatKhauDb) { $giaTri = TaoChuoiNgauNhien 24 }
        # Chèn trước phần tử rỗng cuối (nếu file kết thúc bằng xuống dòng)
        if ($dong.Length -gt 0 -and $dong[$dong.Length - 1] -eq '') {
            $dong = @($dong[0..($dong.Length - 2)]) + @('HOST_DB_READONLY_PASSWORD=' + $giaTri) + @('')
        } else {
            $dong = @($dong) + @('HOST_DB_READONLY_PASSWORD=' + $giaTri)
        }
        $daSua = $true
        Write-Host '[OK] Da them HOST_DB_READONLY_PASSWORD vao .env'
    }

    if ($daSua) {
        [System.IO.File]::WriteAllText($fileEnv, ($dong -join $xuongDong), $utf8)
    }

    if ($canhBaoMatKhauMau) {
        Write-Host '[CANH BAO] Mat khau DB trong .env van la gia tri mau. Giu nguyen vi du lieu PostgreSQL'
        Write-Host '           co the da tao bang mat khau nay. Muon doi: chay reset-du-lieu.bat (xoa du lieu demo).'
    }
    exit 0
}
catch {
    Write-Host ('[LOI] tao-env.ps1: ' + $_.Exception.Message)
    exit 1
}
