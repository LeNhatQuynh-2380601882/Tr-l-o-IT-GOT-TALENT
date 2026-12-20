# Test tu kiem cho Save-AiOffline trong scripts\cai-ai.ps1. In PASS/FAIL <ten>; exit 1 khi sai.
$ErrorActionPreference = 'Stop'
$goc = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
. (Join-Path $goc 'scripts\cai-ai.ps1') -EnvPath 'khong-dung'

$utf8 = New-Object System.Text.UTF8Encoding($false)
$thuMuc = Join-Path ([System.IO.Path]::GetTempPath()) ('caiai-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $thuMuc | Out-Null
$soSai = 0
function Test-Case([string]$ten, [scriptblock]$than) {
    try { if (& $than) { Write-Host "PASS $ten" } else { Write-Host "FAIL $ten"; $script:soSai++ } }
    catch { Write-Host "FAIL $ten ($($_.Exception.Message))"; $script:soSai++ }
}

Test-Case 'Offline_blanks_ai_and_gemini_key_keeps_other_lines' {
    $p = Join-Path $thuMuc 'a.env'
    $dau = "# Chú thích`r`nPOSTGRES_PASSWORD=abc`r`nAI_BASE_URL=https://api.groq.com/openai/v1`r`nAI_API_KEY=k1`r`nAI_MODEL=m1`r`nGEMINI_API_KEY=x`r`nGEMINI_MODEL=gemini-2.0-flash`r`n"
    [System.IO.File]::WriteAllText($p, $dau, $utf8)
    $daXoa = Save-AiOffline -Path $p
    $mong = "# Chú thích`r`nPOSTGRES_PASSWORD=abc`r`nAI_BASE_URL=`r`nAI_API_KEY=`r`nAI_MODEL=`r`nGEMINI_API_KEY=`r`nGEMINI_MODEL=gemini-2.0-flash`r`n"
    ($daXoa -eq $true) -and ([System.IO.File]::ReadAllText($p, $utf8) -ceq $mong)
}

Test-Case 'Offline_without_gemini_key_does_not_add_it' {
    $p = Join-Path $thuMuc 'b.env'
    [System.IO.File]::WriteAllText($p, "AI_BASE_URL=u`nAI_API_KEY=k`nAI_MODEL=m`n", $utf8)
    $daXoa = Save-AiOffline -Path $p
    ($daXoa -eq $false) -and ([System.IO.File]::ReadAllText($p, $utf8) -ceq "AI_BASE_URL=`nAI_API_KEY=`nAI_MODEL=`n")
}

Remove-Item -Recurse -Force $thuMuc
if ($soSai -gt 0) { exit 1 }
Write-Host 'PASS (tat ca)'
exit 0
