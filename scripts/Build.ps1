[CmdletBinding()]
param(
    [ValidateSet('All', 'ChatGPT', 'Antigravity')]
    [string]$Target = 'All',
    [switch]$Verify,
    [switch]$GeneratePreviews,
    [string]$OutDir
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $fw 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw "Windows .NET Framework 4.x x64 compiler not found at: $compiler"
}

$distDir = if ($OutDir) { $OutDir } else { Join-Path $repoRoot 'dist' }
[void][IO.Directory]::CreateDirectory($distDir)

$sharedSources = @(
    'I18n.cs',
    'SecurityPrimitives.cs',
    'DetachedLauncher.cs',
    'AppSettings.cs',
    'UiTheme.cs',
    'SettingsDialog.cs'
) | ForEach-Object { Join-Path $repoRoot (Join-Path 'src\Shared' $_) }

$commonRefs = @(
    '/r:System.Security.dll',
    '/r:System.Web.Extensions.dll',
    '/r:System.Drawing.dll',
    '/r:System.Xaml.dll',
    ("/r:" + (Join-Path $fw 'WPF\PresentationCore.dll')),
    ("/r:" + (Join-Path $fw 'WPF\PresentationFramework.dll')),
    ("/r:" + (Join-Path $fw 'WPF\WindowsBase.dll'))
)

function Invoke-CscBuild {
    param(
        [string]$Label,
        [string]$OutputExe,
        [string[]]$Sources,
        [string[]]$References,
        [string]$ManifestPath,
        [string]$IconPath,
        [string]$TargetType = 'winexe',
        [string]$MainClass = ''
    )

    $argsList = New-Object 'System.Collections.Generic.List[string]'
    $argsList.Add('/nologo')
    $argsList.Add("/target:$TargetType")
    $argsList.Add('/platform:x64')
    $argsList.Add('/optimize+')
    $argsList.Add('/utf8output')
    if ($MainClass) { $argsList.Add("/main:$MainClass") }
    $argsList.Add("/out:$OutputExe")
    foreach ($r in $References) { $argsList.Add($r) }
    if ($IconPath -and (Test-Path -LiteralPath $IconPath -PathType Leaf)) {
        $argsList.Add("/win32icon:$IconPath")
    }
    if ($ManifestPath -and (Test-Path -LiteralPath $ManifestPath -PathType Leaf)) {
        $argsList.Add("/win32manifest:$ManifestPath")
    }
    foreach ($s in $Sources) { $argsList.Add($s) }

    Write-Host "[BUILD] $Label -> $OutputExe"
    & $compiler @($argsList.ToArray())
    if ($LASTEXITCODE -ne 0) {
        throw "Compilation failed for $Label (exit code $LASTEXITCODE)."
    }
}

$builtFiles = New-Object 'System.Collections.Generic.List[string]'
$screenshotsDir = Join-Path $repoRoot 'docs\screenshots'

if ($Target -eq 'All' -or $Target -eq 'ChatGPT') {
    $cgRoot = Join-Path $repoRoot 'src\ChatGPT'
    $cgCore = @('AccountVault.cs', 'CodexLocal.cs', 'MainWindow.cs') | ForEach-Object { Join-Path $cgRoot $_ }
    $cgOut = Join-Path $distDir 'ChatGPT-Account-Switcher.exe'
    $cgManifest = Join-Path $cgRoot 'app.manifest'
    $cgIcon = Join-Path $repoRoot 'assets\chatgpt-switcher.ico'

    Invoke-CscBuild -Label 'ChatGPT-Account-Switcher' `
        -OutputExe $cgOut `
        -Sources ($sharedSources + $cgCore + @(Join-Path $cgRoot 'Program.cs')) `
        -References $commonRefs `
        -ManifestPath $cgManifest `
        -IconPath $cgIcon

    $builtFiles.Add($cgOut)

    if ($Verify -or $GeneratePreviews) {
        $testExe = Join-Path ([IO.Path]::GetTempPath()) ("ai-switcher-chatgpt-tests-" + [guid]::NewGuid().ToString('N') + '.exe')
        try {
            Invoke-CscBuild -Label 'ChatGPTSwitcherTests' `
                -OutputExe $testExe `
                -Sources ($sharedSources + $cgCore + @(Join-Path $repoRoot 'tests\ChatGPTSwitcherTests.cs')) `
                -References $commonRefs `
                -ManifestPath $cgManifest `
                -TargetType 'exe' `
                -MainClass 'ChatGPTSwitcherTests'

            if ($GeneratePreviews) {
                [void][IO.Directory]::CreateDirectory($screenshotsDir)
                & $testExe (Join-Path $screenshotsDir 'chatgpt-switcher-en.png') (Join-Path $screenshotsDir 'chatgpt-switcher-zh.png')
            } else {
                & $testExe
            }
            if ($LASTEXITCODE -ne 0) { throw "ChatGPT verification failed (exit code $LASTEXITCODE)." }
        } finally {
            if (Test-Path -LiteralPath $testExe -PathType Leaf) { Remove-Item -LiteralPath $testExe -Force }
        }
    }
}

if ($Target -eq 'All' -or $Target -eq 'Antigravity') {
    $agRoot = Join-Path $repoRoot 'src\Antigravity'
    $agCore = @('NativeVault.cs', 'AccountCatalog.cs', 'VaultStore.cs', 'AntigravityRuntime.cs', 'AgyDialogs.cs', 'MainWindow.cs') | ForEach-Object { Join-Path $agRoot $_ }
    $agOut = Join-Path $distDir 'Antigravity-Account-Switcher.exe'
    $agManifest = Join-Path $agRoot 'app.manifest'
    $agIcon = Join-Path $repoRoot 'assets\antigravity-switcher.ico'
    $agRefs = $commonRefs + @('/r:System.Net.Http.dll')

    Invoke-CscBuild -Label 'Antigravity-Account-Switcher' `
        -OutputExe $agOut `
        -Sources ($sharedSources + $agCore + @(Join-Path $agRoot 'Program.cs')) `
        -References $agRefs `
        -ManifestPath $agManifest `
        -IconPath $agIcon

    $builtFiles.Add($agOut)

    if ($Verify -or $GeneratePreviews) {
        $testExe = Join-Path ([IO.Path]::GetTempPath()) ("ai-switcher-agy-tests-" + [guid]::NewGuid().ToString('N') + '.exe')
        try {
            Invoke-CscBuild -Label 'AntigravitySwitcherTests' `
                -OutputExe $testExe `
                -Sources ($sharedSources + $agCore + @(Join-Path $repoRoot 'tests\AntigravitySwitcherTests.cs')) `
                -References $agRefs `
                -ManifestPath $agManifest `
                -TargetType 'exe' `
                -MainClass 'AntigravitySwitcherTests'

            if ($GeneratePreviews) {
                [void][IO.Directory]::CreateDirectory($screenshotsDir)
                & $testExe (Join-Path $screenshotsDir 'antigravity-switcher-en.png') (Join-Path $screenshotsDir 'antigravity-switcher-zh.png')
            } else {
                & $testExe
            }
            if ($LASTEXITCODE -ne 0) { throw "Antigravity verification failed (exit code $LASTEXITCODE)." }
        } finally {
            if (Test-Path -LiteralPath $testExe -PathType Leaf) { Remove-Item -LiteralPath $testExe -Force }
        }
    }
}

Write-Host ''
Write-Host '=== Build Artifacts (SHA-256) ==='
$shaLines = New-Object 'System.Collections.Generic.List[string]'
foreach ($f in $builtFiles) {
    $fi = Get-Item -LiteralPath $f
    $hash = (Get-FileHash -LiteralPath $f -Algorithm SHA256).Hash.ToLowerInvariant()
    $sizeKb = [Math]::Round($fi.Length / 1024.0, 1)
    Write-Host ("  {0}  {1}  ({2} KB)" -f $hash, $fi.Name, $sizeKb)
    $shaLines.Add(("{0}  {1}" -f $hash, $fi.Name))
}
if ($shaLines.Count -gt 0) {
    [IO.File]::WriteAllLines((Join-Path $distDir 'SHA256SUMS.txt'), $shaLines, (New-Object System.Text.UTF8Encoding($false)))
}
