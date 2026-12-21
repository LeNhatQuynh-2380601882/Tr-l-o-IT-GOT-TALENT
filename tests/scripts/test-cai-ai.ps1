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

# ---- E1: model Gemini mac dinh + kiem tra that bang 1 lan chat completion (HTTP gia lap) ----

Test-Case 'Gemini_default_model_is_flash_lite_latest' {
    (Get-AiDefaultModel -Provider 'Gemini' -Models @('gemini-2.5-flash', 'gemini-flash-lite-latest', 'gemini-2.0-flash')) -eq 'gemini-flash-lite-latest'
}

Test-Case 'Test_AiKey_sends_one_small_chat_completion_with_chosen_model' {
    $script:yeuCau = @()
    $http = { param($Method, $Url, $Headers, $Body, $TimeoutSec)
        $script:yeuCau += @{ Method = $Method; Url = $Url; Headers = $Headers; Body = $Body }
        @{ Status = 200; Body = '{"choices":[{"message":{"role":"assistant","content":"ok"}}]}' } }
    $kq = Test-AiKey -BaseUrl 'https://x.test/v1/' -ApiKey 'k1' -Model 'gemini-flash-lite-latest' -Http $http
    $r = $script:yeuCau[0]
    $b = $r.Body | ConvertFrom-Json
    $kq.Ok -and $script:yeuCau.Count -eq 1 -and $r.Method -eq 'POST' -and $r.Url -eq 'https://x.test/v1/chat/completions' -and
        $r.Headers['Authorization'] -eq 'Bearer k1' -and $b.model -eq 'gemini-flash-lite-latest' -and
        @($b.messages).Count -eq 1 -and $b.max_tokens -le 16
}

Test-Case 'Test_AiKey_returns_provider_message_without_key' {
    $http = { param($Method, $Url, $Headers, $Body, $TimeoutSec)
        @{ Status = 404; Body = '[{"error":{"code":404,"message":"models/gemini-2.5-flash is no longer available to new users (KHOA-BI-MAT-123)","status":"NOT_FOUND"}}]' } }
    $kq = Test-AiKey -BaseUrl 'https://x.test/v1' -ApiKey 'KHOA-BI-MAT-123' -Model 'gemini-2.5-flash' -Http $http
    (-not $kq.Ok) -and ($kq.Loi -like '*no longer available*') -and ($kq.Loi -like '*404*') -and ($kq.Loi -notlike '*KHOA-BI-MAT-123*')
}

Test-Case 'Test_AiKey_network_error_is_not_ok' {
    $http = { param($Method, $Url, $Headers, $Body, $TimeoutSec) @{ Status = 0; Body = '' } }
    $kq = Test-AiKey -BaseUrl 'https://x.test/v1' -ApiKey 'k' -Model 'm' -Http $http
    (-not $kq.Ok) -and $kq.Loi
}

Test-Case 'Select_model_reasks_after_failed_test_and_returns_working_model' {
    $script:traLoi = @('1', '')   # chon model 1 (hong) roi Enter = mac dinh
    $script:hoi = 0
    $doc = { $a = $script:traLoi[$script:hoi]; $script:hoi++; $a }
    $script:daThu = @()
    $http = { param($Method, $Url, $Headers, $Body, $TimeoutSec)
        $m = ($Body | ConvertFrom-Json).model
        $script:daThu += $m
        if ($m -eq 'gemini-2.5-flash') { return @{ Status = 404; Body = '{"error":{"message":"no longer available to new users"}}' } }
        @{ Status = 200; Body = '{"choices":[{"message":{"content":"ok"}}]}' } }
    $m = Select-WorkingAiModel -BaseUrl 'https://x.test/v1' -ApiKey 'k' -Models @('gemini-2.5-flash', 'gemini-flash-lite-latest') `
        -DefaultModel 'gemini-flash-lite-latest' -ReadAnswer $doc -Http $http
    ($m -eq 'gemini-flash-lite-latest') -and ($script:daThu -join ',') -eq 'gemini-2.5-flash,gemini-flash-lite-latest'
}

Test-Case 'Select_model_gives_up_returns_null' {
    $doc = { '' }
    $http = { param($Method, $Url, $Headers, $Body, $TimeoutSec) @{ Status = 400; Body = '{"error":{"message":"bad"}}' } }
    $m = Select-WorkingAiModel -BaseUrl 'https://x.test/v1' -ApiKey 'k' -Models @('a') -DefaultModel 'a' -ReadAnswer $doc -Http $http -MaxTries 3
    $null -eq $m
}

Remove-Item -Recurse -Force $thuMuc
if ($soSai -gt 0) { exit 1 }
Write-Host 'PASS (tat ca)'
exit 0
