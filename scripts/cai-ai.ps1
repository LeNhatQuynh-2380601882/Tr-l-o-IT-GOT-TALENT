# ============================================================================
# cai-ai.ps1 - cai-ai.bat goi file nay: chon nguon AI, kiem tra khoa, ghi AI_* vao .env
#
# Buoc: chon nguon (1-5) -> dan khoa (an, khong in ra) -> GET {base}/models lay danh sach model
#       -> chon model -> goi THAT 1 lan chat completion ngan voi model da chon (Test-AiKey)
#       -> loi thi in thong bao cua nha cung cap (da che khoa) va hoi lai model
#       -> ghi AI_BASE_URL, AI_API_KEY, AI_MODEL vao .env -> khoi dong lai core-api.
# Loi (khoa sai, mang, model hong) -> in [LOI] va KHONG ghi gi vao .env.
#
# Tham so de kiem thu: -EnvPath (mac dinh .env o thu muc goc), -KhongKhoiDongLai (bo qua docker compose).
# Phan menu chi chay khi file duoc goi truc tiep; dot-source (. cai-ai.ps1) chi nap cac ham.
# Chuoi in ra man hinh khong dau (tranh loi bang ma tren Windows PowerShell 5.1).
# ============================================================================
param(
    [string]$EnvPath = '',
    [switch]$KhongKhoiDongLai
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'env-file.ps1')

# Dia chi Ollama: may chu go tren host, nhung core-api chay trong container nen ghi host.docker.internal
$script:OllamaKiemTra = 'http://localhost:11434/v1'
$script:OllamaTrongContainer = 'http://host.docker.internal:11434/v1'

# Danh sach nguon AI theo so thu tu trong menu
function Get-AiProviderList {
    return @(
        @{ So = 1; Ten = 'Gemini';     Base = 'https://generativelanguage.googleapis.com/v1beta/openai/'; CanKhoa = $true;  Link = 'https://aistudio.google.com/apikey' },
        @{ So = 2; Ten = 'Groq';       Base = 'https://api.groq.com/openai/v1';                           CanKhoa = $true;  Link = 'https://console.groq.com/keys' },
        @{ So = 3; Ten = 'OpenRouter'; Base = 'https://openrouter.ai/api/v1';                             CanKhoa = $true;  Link = 'https://openrouter.ai/keys' },
        @{ So = 4; Ten = 'Ollama';     Base = $script:OllamaTrongContainer;                               CanKhoa = $false; Link = 'https://ollama.com/download' }
    )
}

# Goi HTTP that. Tra ve @{ Status (0 = khong ket noi duoc); Body (chuoi) }. Khong bao gio nem loi ra ngoai.
# Test thay ham nay bang scriptblock cung tham so (-Http).
function Invoke-AiHttp {
    param([string]$Method, [string]$Url, [hashtable]$Headers, [string]$Body, [int]$TimeoutSec)
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    } catch { }
    try {
        $tham = @{ Uri = $Url; Method = $Method; Headers = $Headers; TimeoutSec = $TimeoutSec; UseBasicParsing = $true }
        if ($Body) {
            $tham['Body'] = [System.Text.Encoding]::UTF8.GetBytes($Body)
            $tham['ContentType'] = 'application/json; charset=utf-8'
        }
        $r = Invoke-WebRequest @tham
        return @{ Status = [int]$r.StatusCode; Body = [string]$r.Content }
    } catch {
        $ma = 0
        if ($_.Exception.Response) { $ma = [int]$_.Exception.Response.StatusCode }
        $noiDung = ''
        if ($_.ErrorDetails -and $_.ErrorDetails.Message) { $noiDung = [string]$_.ErrorDetails.Message }
        elseif ($_.Exception.Response) {
            try {
                $doc = New-Object System.IO.StreamReader($_.Exception.Response.GetResponseStream())
                $noiDung = $doc.ReadToEnd()
            } catch { }
        }
        return @{ Status = $ma; Body = $noiDung }
    }
}

# Lay thong bao loi cua nha cung cap tu than tra ve ({"error":{"message"}}, [{"error":...}] cua Gemini...),
# che khoa (neu nha cung cap lap lai khoa), cat ngan. Khong bao gio in khoa.
function Get-AiErrorMessage {
    param([AllowEmptyString()][string]$Body, [AllowEmptyString()][string]$ApiKey = '')
    $tin = ''
    if ($Body) {
        try {
            $j = $Body | ConvertFrom-Json
            if ($j -is [array] -and $j.Count -gt 0) { $j = $j[0] }
            if ($j.error -and $j.error.message) { $tin = [string]$j.error.message }
            elseif ($j.error -is [string]) { $tin = [string]$j.error }
            elseif ($j.message) { $tin = [string]$j.message }
        } catch { }
        if (-not $tin) { $tin = $Body }
    }
    if ($ApiKey) { $tin = $tin.Replace($ApiKey, '****') }
    $tin = ($tin -replace '\s+', ' ').Trim()
    if ($tin.Length -gt 300) { $tin = $tin.Substring(0, 300) + '...' }
    return $tin
}

function New-AiHeaders([string]$ApiKey) {
    $h = @{}
    if ($ApiKey) { $h['Authorization'] = 'Bearer ' + $ApiKey }
    return $h
}

# Goi GET {base}/models. Tra ve @{ Ok; Models (mang id); Loi }. Khong bao gio nem loi ra ngoai.
function Get-AiModelList {
    param(
        [Parameter(Mandatory = $true)][string]$BaseUrl,
        [AllowEmptyString()][string]$ApiKey = '',
        [int]$TimeoutSec = 25,
        [scriptblock]$Http = ${function:Invoke-AiHttp}
    )
    $r = & $Http 'GET' ($BaseUrl.TrimEnd('/') + '/models') (New-AiHeaders $ApiKey) '' $TimeoutSec
    $ma = [int]$r.Status
    if ($ma -eq 401 -or $ma -eq 403) { return @{ Ok = $false; Models = @(); Loi = "Khoa bi tu choi (HTTP $ma). Kiem tra lai khoa." } }
    if ($ma -eq 0) { return @{ Ok = $false; Models = @(); Loi = 'Khong ket noi duoc (kiem tra mang, hoac Ollama da chay chua).' } }
    if ($ma -lt 200 -or $ma -gt 299) { return @{ Ok = $false; Models = @(); Loi = "May chu tra loi loi HTTP ${ma}: $(Get-AiErrorMessage -Body $r.Body -ApiKey $ApiKey)" } }
    $ds = @()
    try {
        $tl = $r.Body | ConvertFrom-Json
        if ($tl -and $tl.data) {
            foreach ($m in $tl.data) {
                if ($m.id) { $ds += ([string]$m.id -replace '^models/', '') }
            }
        }
    } catch { }
    if ($ds.Count -eq 0) { return @{ Ok = $false; Models = @(); Loi = 'May chu khong tra ve model nao.' } }
    return @{ Ok = $true; Models = $ds; Loi = '' }
}

# Kiem tra THAT: 1 lan POST {base}/chat/completions voi model da chon, 1 tin nhan ngan, max_tokens nho.
# Tra ve @{ Ok; Loi }; Loi la thong bao cua nha cung cap (da che khoa). Khong bao gio nem loi ra ngoai.
function Test-AiKey {
    param(
        [Parameter(Mandatory = $true)][string]$BaseUrl,
        [AllowEmptyString()][string]$ApiKey = '',
        [Parameter(Mandatory = $true)][string]$Model,
        [int]$TimeoutSec = 25,
        [scriptblock]$Http = ${function:Invoke-AiHttp}
    )
    $than = @{ model = $Model; messages = @(@{ role = 'user'; content = 'Tra loi mot chu: ok' }); max_tokens = 5 } | ConvertTo-Json -Depth 5 -Compress
    $r = & $Http 'POST' ($BaseUrl.TrimEnd('/') + '/chat/completions') (New-AiHeaders $ApiKey) $than $TimeoutSec
    $ma = [int]$r.Status
    if ($ma -ge 200 -and $ma -le 299) { return @{ Ok = $true; Loi = '' } }
    if ($ma -eq 0) { return @{ Ok = $false; Loi = 'Khong ket noi duoc (kiem tra mang, hoac Ollama da chay chua).' } }
    $tin = Get-AiErrorMessage -Body $r.Body -ApiKey $ApiKey
    if (-not $tin) { $tin = '(khong co noi dung)' }
    return @{ Ok = $false; Loi = "HTTP ${ma}: $tin" }
}

# Hoi chon model roi kiem tra that; model hong thi in loi cua nha cung cap va hoi lai.
# Tra ve ten model dung duoc, hoac $null sau MaxTries lan (khi do KHONG ghi gi vao .env).
function Select-WorkingAiModel {
    param(
        [Parameter(Mandatory = $true)][string]$BaseUrl,
        [AllowEmptyString()][string]$ApiKey = '',
        [Parameter(Mandatory = $true)][string[]]$Models,
        [AllowEmptyString()][string]$DefaultModel = '',
        [Parameter(Mandatory = $true)][scriptblock]$ReadAnswer,
        [int]$TimeoutSec = 25,
        [int]$MaxTries = 5,
        [scriptblock]$Http = ${function:Invoke-AiHttp}
    )
    $hien = @($Models | Select-Object -First 20)
    for ($lan = 1; $lan -le $MaxTries; $lan++) {
        $traLoi = [string](& $ReadAnswer)
        $traLoi = $traLoi.Trim()
        $model = $DefaultModel
        if ($traLoi) {
            $so = 0
            if ([int]::TryParse($traLoi, [ref]$so) -and $so -ge 1 -and $so -le $hien.Count) { $model = $hien[$so - 1] }
            else { $model = $traLoi }
        }
        if (-not $model) { Write-Host '[LOI] Chua chon model.'; continue }
        Write-Host "Dang thu model $model ..."
        $kq = Test-AiKey -BaseUrl $BaseUrl -ApiKey $ApiKey -Model $model -TimeoutSec $TimeoutSec -Http $Http
        if ($kq.Ok) { return $model }
        Write-Host "[LOI] Model '$model' khong dung duoc: $($kq.Loi)"
        Write-Host 'Chon model khac.'
    }
    return $null
}

# Goi y model mac dinh theo nguon
function Get-AiDefaultModel {
    param(
        [Parameter(Mandatory = $true)][string]$Provider,
        [Parameter(Mandatory = $true)][string[]]$Models
    )
    if ($Models.Count -eq 0) { return $null }
    switch ($Provider) {
        # gemini-2.5-flash da bi Google ngung cho nguoi dung moi (404 "no longer available to new users")
        'Gemini'     { if ($Models -contains 'gemini-flash-lite-latest') { return 'gemini-flash-lite-latest' } }
        'Groq'       { if ($Models -contains 'llama-3.3-70b-versatile') { return 'llama-3.3-70b-versatile' } }
        'OpenRouter' { foreach ($m in $Models) { if ($m -like '*:free') { return $m } } }
    }
    return $Models[0]
}

# Ghi ba bien AI_* vao .env (chi goi khi da kiem tra thanh cong, hoac khi chon offline voi gia tri rong)
function Save-AiSettings {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [AllowEmptyString()][string]$BaseUrl,
        [AllowEmptyString()][string]$ApiKey,
        [AllowEmptyString()][string]$Model
    )
    Set-EnvFileValue -Path $Path -Name 'AI_BASE_URL' -Value $BaseUrl
    Set-EnvFileValue -Path $Path -Name 'AI_API_KEY' -Value $ApiKey
    Set-EnvFileValue -Path $Path -Name 'AI_MODEL' -Value $Model
}

# Che do offline: xoa AI_* va GEMINI_API_KEY (neu dang co) vi loi se quay ve GeminiClient khi con GEMINI_API_KEY.
# GEMINI_MODEL giu nguyen. Tra ve $true neu da xoa GEMINI_API_KEY cu.
function Save-AiOffline {
    param([Parameter(Mandatory = $true)][string]$Path)
    Save-AiSettings -Path $Path -BaseUrl '' -ApiKey '' -Model ''
    $cu = Get-EnvFileValue -Path $Path -Name 'GEMINI_API_KEY'
    if ($cu) {
        Set-EnvFileValue -Path $Path -Name 'GEMINI_API_KEY' -Value ''
        return $true
    }
    return $false
}

function ConvertTo-PlainText([System.Security.SecureString]$Secure) {
    $ptr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($Secure)
    try { return [System.Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr) }
    finally { [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
}

function Invoke-CaiAiMenu {
    param([string]$Path, [bool]$BoQuaKhoiDong)

    if (-not (Test-Path -LiteralPath $Path)) {
        Write-Host '[LOI] Khong thay file .env. Hay chay start.bat mot lan de tao .env.'
        return 1
    }

    Write-Host ''
    Write-Host '=== Chon nguon AI cho tro ly ==='
    Write-Host ' 1. Gemini      (mien phi, can khoa)   https://aistudio.google.com/apikey'
    Write-Host ' 2. Groq        (mien phi, can khoa)   https://console.groq.com/keys'
    Write-Host ' 3. OpenRouter  (co model :free)       https://openrouter.ai/keys'
    Write-Host ' 4. Ollama      (chay tren may, khong can khoa)   https://ollama.com/download'
    Write-Host ' 5. Khong dung AI (che do offline)'
    Write-Host ''
    $chon = (Read-Host 'Nhap so (1-5)').Trim()

    if ($chon -eq '5') {
        $daXoaGemini = Save-AiOffline -Path $Path
        Write-Host '[OK] Da tat AI: tro ly chay che do offline.'
        if ($daXoaGemini) {
            Write-Host '[OK] Da xoa GEMINI_API_KEY cu de tro ly chay offline. Muon dung lai Gemini: chay cai-ai.bat, chon 1.'
        }
        $dangDung = 'Offline'
    } else {
        $ncc = $null
        foreach ($p in (Get-AiProviderList)) { if ("$($p.So)" -eq $chon) { $ncc = $p } }
        if ($null -eq $ncc) { Write-Host '[LOI] Lua chon khong hop le.'; return 1 }

        $khoa = ''
        if ($ncc.CanKhoa) {
            Write-Host "Lay khoa tai: $($ncc.Link)"
            $an = Read-Host 'Dan khoa API (an, khong hien tren man hinh)' -AsSecureString
            $khoa = (ConvertTo-PlainText $an).Trim()
            if (-not $khoa) { Write-Host '[LOI] Chua nhap khoa.'; return 1 }
        } else {
            Write-Host "Can cai Ollama truoc: $($ncc.Link)"
        }

        $diaChiKiemTra = $ncc.Base
        $timeout = 25
        if ($ncc.Ten -eq 'Ollama') { $diaChiKiemTra = $script:OllamaKiemTra; $timeout = 90 }

        Write-Host 'Dang kiem tra khoa...'
        $kq = Get-AiModelList -BaseUrl $diaChiKiemTra -ApiKey $khoa -TimeoutSec $timeout
        if (-not $kq.Ok) {
            Write-Host "[LOI] $($kq.Loi)"
            Write-Host '.env chua bi thay doi.'
            return 1
        }

        $hien = @($kq.Models | Select-Object -First 20)
        $macDinh = Get-AiDefaultModel -Provider $ncc.Ten -Models $kq.Models
        Write-Host ''
        Write-Host 'Cac model co san (toi da 20):'
        $i = 1
        foreach ($m in $hien) { Write-Host ("  {0,2}. {1}" -f $i, $m); $i++ }
        Write-Host ''
        $hoiModel = { Read-Host "Nhap so hoac ten model (Enter = $macDinh)" }.GetNewClosure()
        $model = Select-WorkingAiModel -BaseUrl $diaChiKiemTra -ApiKey $khoa -Models $kq.Models -DefaultModel $macDinh `
            -ReadAnswer $hoiModel -TimeoutSec $timeout
        if (-not $model) {
            Write-Host '[LOI] Khong co model nao chay duoc. .env chua bi thay doi.'
            return 1
        }

        Save-AiSettings -Path $Path -BaseUrl $ncc.Base -ApiKey $khoa -Model $model
        Write-Host '[OK] Da ghi AI_BASE_URL, AI_API_KEY, AI_MODEL vao .env'
        $dangDung = "$($ncc.Ten) / $model"
    }

    if (-not $BoQuaKhoiDong) {
        Write-Host 'Dang khoi dong lai core-api...'
        Push-Location (Split-Path -Parent $Path)
        try {
            & docker compose up -d core-api
            if ($LASTEXITCODE -ne 0) { Write-Host '[LOI] docker compose that bai. Chay start.bat de khoi dong.'; return 1 }
        } finally { Pop-Location }
    }
    Write-Host "Tro ly dang dung: $dangDung"
    return 0
}

# Chi chay menu khi duoc goi truc tiep (khong phai dot-source)
if ($MyInvocation.InvocationName -ne '.') {
    if (-not $EnvPath) { $EnvPath = Join-Path (Split-Path -Parent $PSScriptRoot) '.env' }
    $ma = Invoke-CaiAiMenu -Path $EnvPath -BoQuaKhoiDong ([bool]$KhongKhoiDongLai)
    exit ([int]$ma)
}
