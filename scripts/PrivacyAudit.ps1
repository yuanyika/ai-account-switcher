[CmdletBinding()]
param(
    [string]$RepoRoot,
    [switch]$IncludeUntracked
)

$ErrorActionPreference = 'Stop'
$root = if ($RepoRoot) { [IO.Path]::GetFullPath($RepoRoot) } else { Split-Path -Parent $PSScriptRoot }

$skipDirs = @('\.git\', '\dist\', '\bin\', '\obj\')
$binaryExts = @('.png', '.jpg', '.jpeg', '.gif', '.webp', '.ico', '.exe', '.dll', '.pdb', '.zip')
$forbiddenExts = @('.dpapi', '.lnk', '.log', '.pem', '.key', '.p12', '.pfx')
$forbiddenNames = @('auth.json', 'accounts.json', 'accounts-v2.json', 'ui-meta.json', 'settings.json', '.env')

# Strict allowlist for example/synthetic email domains permitted in docs & tests
$allowedEmailDomains = @(
    'example.test',
    'example.com',
    'example.org',
    'example.net',
    'users.noreply.github.com'
)

# Rules never print matched line content (only rule name, path, and line number) so secrets are NEVER echoed into CI logs.
$forbiddenPatterns = @(
    @{ Name = 'Hardcoded Windows user profile path'; Regex = '(?i)C:\\Users\\[^\\\s''"]+' },
    @{ Name = 'OpenAI/Anthropic style API key'; Regex = '\bsk-(?:proj-|ant-)?[A-Za-z0-9_-]{20,}\b' },
    @{ Name = 'GitHub personal/OAuth token'; Regex = '\b(?:gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,})\b' },
    @{ Name = 'Google API key or OAuth access token'; Regex = '\b(?:AIza[0-9A-Za-z_-]{35}|ya29\.[0-9A-Za-z._-]{20,})\b' },
    @{ Name = 'Slack/AWS credential token'; Regex = '\b(?:xox[baprs]-[0-9A-Za-z-]{10,}|AKIA[0-9A-Z]{16})\b' },
    @{ Name = 'Private key header'; Regex = '-{5}BEGIN (?:RSA |EC |OPENSSH |DSA )?PRIVATE KEY-{5}' }
)
$emailRegex = [regex]::new('(?i)\b[a-z0-9._%+-]+@([a-z0-9-]+(?:\.[a-z0-9-]+)*\.[a-z]{2,})\b')

function Get-CandidateFiles {
    param([string]$BaseDir, [bool]$ScanAll)
    $gitDir = Join-Path $BaseDir '.git'
    if (-not $ScanAll -and (Test-Path -LiteralPath $gitDir) -and (Get-Command git -ErrorAction SilentlyContinue)) {
        $raw = & git -C $BaseDir ls-files -z 2>$null
        if ($LASTEXITCODE -eq 0 -and $null -ne $raw) {
            $joined = ($raw -join '')
            $list = New-Object 'System.Collections.Generic.List[IO.FileInfo]'
            foreach ($rel in ($joined -split "`0")) {
                if ([string]::IsNullOrWhiteSpace($rel)) { continue }
                $full = Join-Path $BaseDir ($rel -replace '/', '\')
                if (Test-Path -LiteralPath $full -PathType Leaf) {
                    $list.Add((Get-Item -LiteralPath $full))
                }
            }
            return $list
        }
    }

    $result = New-Object 'System.Collections.Generic.List[IO.FileInfo]'
    Get-ChildItem -LiteralPath $BaseDir -Recurse -File -Force | ForEach-Object {
        $full = $_.FullName
        foreach ($skip in $skipDirs) {
            if ($full.IndexOf($skip, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return }
        }
        $result.Add($_)
    }
    return $result
}

$files = Get-CandidateFiles -BaseDir $root -ScanAll ([bool]$IncludeUntracked)
$findings = New-Object 'System.Collections.Generic.List[string]'

foreach ($file in $files) {
    $rel = $file.FullName.Substring($root.Length).TrimStart('\')
    $ext = $file.Extension.ToLowerInvariant()
    $name = $file.Name.ToLowerInvariant()

    if ($ext -in $forbiddenExts -or $name -in $forbiddenNames -or $name.StartsWith('.env.')) {
        $findings.Add(("[Forbidden sensitive filename] {0}" -f $rel))
        continue
    }

    if ($ext -in $binaryExts) { continue }

    $lines = [IO.File]::ReadAllLines($file.FullName, [Text.Encoding]::UTF8)
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        foreach ($rule in $forbiddenPatterns) {
            if ([Text.RegularExpressions.Regex]::IsMatch($line, $rule.Regex)) {
                # Deliberately redact line content: only emit rule name, relative path, and line number
                $findings.Add(("[{0}] {1}:{2}" -f $rule.Name, $rel, ($i + 1)))
            }
        }
        foreach ($m in $emailRegex.Matches($line)) {
            $domain = $m.Groups[1].Value.ToLowerInvariant()
            if ($domain -notin $allowedEmailDomains) {
                $findings.Add(("[Non-example email domain] {0}:{1}" -f $rel, ($i + 1)))
            }
        }
    }
}

if ($findings.Count -gt 0) {
    Write-Host 'PRIVACY AUDIT FAILED (matched line contents redacted):' -ForegroundColor Red
    foreach ($item in $findings) { Write-Host ("  " + $item) -ForegroundColor Red }
    exit 1
}

Write-Host ("PASS [PrivacyAudit]: No matches found under configured audit rules across {0} checked file(s)." -f $files.Count)
exit 0
