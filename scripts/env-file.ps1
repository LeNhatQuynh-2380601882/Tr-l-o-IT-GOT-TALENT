# ============================================================================
# env-file.ps1 - ham dung chung doc/ghi file .env (dot-source: . env-file.ps1)
#   Get-EnvFileValue -Path <file> -Name <ten>            -> chuoi, hoac $null neu khong co
#   Set-EnvFileValue -Path <file> -Name <ten> -Value <v> -> sua dong co san hoac them cuoi file
# Giu nguyen cac dong khac (ke ca chu thich tieng Viet), giu kieu xuong dong CRLF/LF,
# ghi UTF-8 khong BOM. Ten ham dai dang Verb-Noun de khong trung alias co san cua PowerShell.
# ============================================================================

function Read-EnvFileText([string]$Path) {
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    return [System.IO.File]::ReadAllText($Path, $utf8)
}

function Get-EnvFileValue {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Name
    )
    if (-not (Test-Path -LiteralPath $Path)) { return $null }
    $mau = '^\s*' + [regex]::Escape($Name) + '='
    foreach ($dong in (Read-EnvFileText $Path) -split "\r?\n") {
        if ($dong -match $mau) {
            return $dong.Substring($dong.IndexOf('=') + 1)
        }
    }
    return $null
}

function Set-EnvFileValue {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][AllowEmptyString()][string]$Value
    )
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    $noiDung = ''
    if (Test-Path -LiteralPath $Path) { $noiDung = Read-EnvFileText $Path }

    $xuongDong = "`n"
    if ($noiDung.Contains("`r`n")) { $xuongDong = "`r`n" }

    $dong = New-Object System.Collections.Generic.List[string]
    if ($noiDung.Length -gt 0) {
        foreach ($d in ($noiDung -split "\r?\n")) { $dong.Add($d) }
        # Dong rong cuoi cung chi la dau xuong dong cuoi file, bo di roi them lai khi ghi
        if ($dong.Count -gt 0 -and $dong[$dong.Count - 1] -eq '') { $dong.RemoveAt($dong.Count - 1) }
    }

    $mau = '^\s*' + [regex]::Escape($Name) + '='
    $daSua = $false
    for ($i = 0; $i -lt $dong.Count; $i++) {
        if ($dong[$i] -match $mau) {
            $dong[$i] = $Name + '=' + $Value
            $daSua = $true
            break
        }
    }
    if (-not $daSua) { $dong.Add($Name + '=' + $Value) }

    $ra = ($dong -join $xuongDong) + $xuongDong
    [System.IO.File]::WriteAllText($Path, $ra, $utf8)
}
