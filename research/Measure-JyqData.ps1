<#
.SYNOPSIS
    Strictly read-only, desensitized metadata sampler & differ for Jingyeqian local data files.
.DESCRIPTION
    Follows AGENTS.md privacy boundaries:
    - Opens files strictly read-only with FileShare.ReadWrite (never locks or modifies files).
    - Records ONLY sanitized path, byte size, UTC last-write time, 16-byte magic header classification, and SHA256 hash.
    - NEVER reads, logs, or prints note text, credentials, cookies, or OS usernames.
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\research\Measure-JyqData.ps1 -Label S0 -OutFile "$env:TEMP\jyq-S0.json"
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\research\Measure-JyqData.ps1 -CompareBefore "$env:TEMP\jyq-S0.json" -CompareAfter "$env:TEMP\jyq-S1.json"
#>
param(
    [string]$DataDir = (Join-Path $env:APPDATA 'jingyeqian'),
    [string]$Label = 'S0',
    [string]$OutFile = '',
    [string]$CompareBefore = '',
    [string]$CompareAfter = '',
    [string[]]$Extensions = @('.jyq', '.db', '.sqlite', '.sqlite3', '.xml', '.json', '.dat', '.ini', '.config')
)

$ErrorActionPreference = 'Stop'

function Get-SanitizedRelPath([string]$root, [string]$fullPath) {
    $rel = $fullPath.Substring($root.TrimEnd('\').Length).TrimStart('\')
    $segments = $rel.Split('\')
    $sanitized = New-Object System.Collections.Generic.List[string]
    for ($i = 0; $i -lt $segments.Length; $i++) {
        $seg = $segments[$i]
        # Mask numeric/UID/email-like account directory names while keeping filenames with extension readable
        $isLast = ($i -eq $segments.Length - 1)
        if (-not $isLast -and ($seg -match '^\d{5,}$' -or $seg -match '^[a-fA-F0-9]{16,}$' -or $seg -match '@')) {
            $sanitized.Add('<account_dir>')
        }
        elseif ($isLast -and $seg -match '^[a-fA-F0-9]{16,}(\.[^.]+)$') {
            $sanitized.Add('<hash_id>' + $Matches[1])
        }
        elseif ($isLast -and $seg -match '^\d{5,}_(.+)$') {
            $sanitized.Add('<uid>_' + $Matches[1])
        }
        else {
            $sanitized.Add($seg)
        }
    }
    return ($sanitized -join '/')
}

function Get-FileMetadataReadOnly([string]$filePath) {
    $fi = Get-Item -LiteralPath $filePath
    $magicHex = ''
    $formatHint = 'empty'
    $sha256Hex = ''
    $fs = [System.IO.File]::Open($filePath, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
    try {
        if ($fi.Length -gt 0) {
            $buf = New-Object byte[] ([Math]::Min(16, [int]$fi.Length))
            $read = $fs.Read($buf, 0, $buf.Length)
            $magicHex = ([System.BitConverter]::ToString($buf, 0, $read)).Replace('-', ' ')
            $ascii = [System.Text.Encoding]::ASCII.GetString($buf, 0, $read)
            if ($ascii.StartsWith('SQLite format 3')) { $formatHint = 'SQLite3' }
            elseif ($read -ge 2 -and $buf[0] -eq 0x50 -and $buf[1] -eq 0x4B) { $formatHint = 'ZIP/Container' }
            elseif ($ascii.TrimStart().StartsWith('{') -or $ascii.TrimStart().StartsWith('[')) { $formatHint = 'JSON-like' }
            elseif ($ascii.TrimStart().StartsWith('<')) { $formatHint = 'XML-like' }
            else { $formatHint = 'Opaque/CustomBinary' }
            $fs.Position = 0
        }
        $sha = [System.Security.Cryptography.SHA256]::Create()
        try {
            $hashBytes = $sha.ComputeHash($fs)
            $sha256Hex = ([System.BitConverter]::ToString($hashBytes)).Replace('-', '').ToLowerInvariant()
        }
        finally { $sha.Dispose() }
    }
    finally { $fs.Dispose() }

    return [PSCustomObject]@{
        Length     = $fi.Length
        LastWrite  = $fi.LastWriteTimeUtc.ToString('yyyy-MM-ddTHH:mm:ssZ')
        FormatHint = $formatHint
        MagicHex   = $magicHex
        Sha256     = $sha256Hex
    }
}

if ($CompareBefore -and $CompareAfter) {
    $sBefore = Get-Content -LiteralPath $CompareBefore -Raw -Encoding UTF8 | ConvertFrom-Json
    $sAfter = Get-Content -LiteralPath $CompareAfter -Raw -Encoding UTF8 | ConvertFrom-Json
    $mapBefore = @{}
    foreach ($f in $sBefore.Files) { $mapBefore[$f.RelPath] = $f }
    $mapAfter = @{}
    foreach ($f in $sAfter.Files) { $mapAfter[$f.RelPath] = $f }

    $allKeys = @($mapBefore.Keys) + @($mapAfter.Keys) | Sort-Object -Unique
    $changes = 0
    Write-Output ("### Snapshot Diff: {0} ({1}) -> {2} ({3})" -f $sBefore.Label, $sBefore.CapturedAtUtc, $sAfter.Label, $sAfter.CapturedAtUtc)
    Write-Output '| File (Desensitized) | Status | Size Delta | Format | SHA256 Prefix (Before -> After) |'
    Write-Output '| --- | --- | --- | --- | --- |'
    foreach ($k in $allKeys) {
        $b = $mapBefore[$k]
        $a = $mapAfter[$k]
        if ($b -and -not $a) {
            $changes++
            Write-Output ("| ``{0}`` | REMOVED | -{1} B | {2} | ``{3}`` -> (none) |" -f $k, $b.Length, $b.FormatHint, $b.Sha256.Substring(0, 12))
        }
        elseif (-not $b -and $a) {
            $changes++
            Write-Output ("| ``{0}`` | ADDED | +{1} B | {2} | (none) -> ``{3}`` |" -f $k, $a.Length, $a.FormatHint, $a.Sha256.Substring(0, 12))
        }
        elseif ($b.Sha256 -ne $a.Sha256 -or $b.Length -ne $a.Length) {
            $changes++
            $delta = $a.Length - $b.Length
            $deltaStr = if ($delta -ge 0) { "+$delta B" } else { "$delta B" }
            Write-Output ("| ``{0}`` | MODIFIED | {1} | {2} | ``{3}`` -> ``{4}`` |" -f $k, $deltaStr, $a.FormatHint, $b.Sha256.Substring(0, 12), $a.Sha256.Substring(0, 12))
        }
    }
    if ($changes -eq 0) {
        Write-Output ("| (all {0} tracked files) | UNCHANGED | 0 B | - | identical SHA256 |" -f $allKeys.Count)
    }
    exit 0
}

if (-not (Test-Path -LiteralPath $DataDir)) {
    Write-Error "Data directory not found: $DataDir"
    exit 1
}

$extSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
foreach ($e in $Extensions) { [void]$extSet.Add($e) }

$files = Get-ChildItem -LiteralPath $DataDir -Recurse -File -ErrorAction SilentlyContinue |
    Where-Object {
        $extSet.Contains($_.Extension) -and
        $_.Name -notmatch 'cookie|token|credential|login|session'
    } | Sort-Object FullName

$records = New-Object System.Collections.Generic.List[object]
foreach ($f in $files) {
    try {
        $meta = Get-FileMetadataReadOnly $f.FullName
        $records.Add([PSCustomObject]@{
            RelPath    = Get-SanitizedRelPath $DataDir $f.FullName
            Extension  = $f.Extension.ToLowerInvariant()
            Length     = $meta.Length
            LastWrite  = $meta.LastWrite
            FormatHint = $meta.FormatHint
            MagicHex   = $meta.MagicHex
            Sha256     = $meta.Sha256
        })
    }
    catch {
        $records.Add([PSCustomObject]@{
            RelPath    = Get-SanitizedRelPath $DataDir $f.FullName
            Extension  = $f.Extension.ToLowerInvariant()
            Length     = $f.Length
            LastWrite  = $f.LastWriteTimeUtc.ToString('yyyy-MM-ddTHH:mm:ssZ')
            FormatHint = 'Locked/Unreadable'
            MagicHex   = ''
            Sha256     = ''
        })
    }
}

$snapshot = [PSCustomObject]@{
    Label         = $Label
    CapturedAtUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    RootAlias     = '%AppData%/jingyeqian'
    FileCount     = $records.Count
    Files         = $records
}

if ($OutFile) {
    $parent = Split-Path -Parent $OutFile
    if ($parent -and -not (Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
    $snapshot | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $OutFile -Encoding UTF8
}

Write-Output ("Snapshot [{0}] at {1} ({2} candidate files in {3})" -f $snapshot.Label, $snapshot.CapturedAtUtc, $snapshot.FileCount, $snapshot.RootAlias)
$records | Select-Object RelPath, Length, FormatHint, LastWrite, @{N='Sha256Prefix';E={ if ($_.Sha256.Length -ge 12) { $_.Sha256.Substring(0,12) } else { '' } }} | Format-Table -AutoSize
