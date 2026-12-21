# Test tu kiem cho scripts\env-file.ps1. In PASS hoac FAIL <ten>; exit 1 khi co test sai.
$ErrorActionPreference = 'Stop'
$goc = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
. (Join-Path $goc 'scripts\env-file.ps1')

$utf8 = New-Object System.Text.UTF8Encoding($false)
$thuMuc = Join-Path ([System.IO.Path]::GetTempPath()) ('envtest-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $thuMuc | Out-Null
$soSai = 0

function Test-Case([string]$ten, [scriptblock]$thanCase) {
    try {
        $ok = & $thanCase
        if ($ok) { Write-Host "PASS $ten" } else { Write-Host "FAIL $ten"; $script:soSai++ }
    } catch {
        Write-Host "FAIL $ten ($($_.Exception.Message))"; $script:soSai++
    }
}

Test-Case 'EnvFile_preserves_crlf_comments_and_appends_missing_key' {
    $p = Join-Path $thuMuc 'a.env'
    $dau = "# Chú thích tiếng Việt: giữ nguyên`r`nPOSTGRES_PASSWORD=abc`r`n`r`n# Nguồn AI`r`nAI_BASE_URL=https://cu.example/v1`r`nAI_API_KEY=`r`n"
    [System.IO.File]::WriteAllText($p, $dau, $utf8)
    Set-EnvFileValue -Path $p -Name 'AI_BASE_URL' -Value 'https://moi.example/v1'
    Set-EnvFileValue -Path $p -Name 'AI_MODEL' -Value 'm1'
    $bytes = [System.IO.File]::ReadAllBytes($p)
    $coBom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
    $ra = $utf8.GetString($bytes)
    $mong = "# Chú thích tiếng Việt: giữ nguyên`r`nPOSTGRES_PASSWORD=abc`r`n`r`n# Nguồn AI`r`nAI_BASE_URL=https://moi.example/v1`r`nAI_API_KEY=`r`nAI_MODEL=m1`r`n"
    (-not $coBom) -and ($ra -ceq $mong)
}

Test-Case 'Value_with_special_chars_roundtrips' {
    $p = Join-Path $thuMuc 'b.env'
    [System.IO.File]::WriteAllText($p, "A=1`n", $utf8)
    $v = 'https://x.example/v1beta/openai/?a=b&c=d:e=f'
    Set-EnvFileValue -Path $p -Name 'AI_BASE_URL' -Value $v
    ((Get-EnvFileValue -Path $p -Name 'AI_BASE_URL') -ceq $v) -and ((Get-EnvFileValue -Path $p -Name 'A') -ceq '1')
}

Test-Case 'LF_file_stays_lf_and_missing_returns_null' {
    $p = Join-Path $thuMuc 'c.env'
    [System.IO.File]::WriteAllText($p, "A=1`nB=2", $utf8)
    Set-EnvFileValue -Path $p -Name 'C' -Value '3'
    $ra = [System.IO.File]::ReadAllText($p, $utf8)
    ($ra -ceq "A=1`nB=2`nC=3`n") -and ($null -eq (Get-EnvFileValue -Path $p -Name 'ZZZ'))
}

Remove-Item -Recurse -Force $thuMuc
if ($soSai -gt 0) { exit 1 }
Write-Host 'PASS (tat ca)'
exit 0
