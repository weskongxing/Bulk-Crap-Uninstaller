#requires -Version 5.1
<#
.SYNOPSIS
    Safely and repeatably syncs whitelisted upstream BCU backend paths into the
    WinUI 3 decoupled fork without touching BulkCrapUninstaller.Application or
    BulkCrapUninstaller.WinUI.

.DESCRIPTION
    1. Fetches the upstream remote (with automatic Schannel fallback on SSL errors).
    2. Computes the upstream diff range from the last synced commit (or git merge-base).
    3. Selectively 3-way merges whitelisted backend paths while excluding deleted
       WinForms UI folders/files and strictly protecting fork-owned projects.
    4. Reports all new upstream commits touching source/BulkCrapUninstaller/Functions/
       as an actionable diff review checklist mapped to BulkCrapUninstaller.Application.
    5. Runs the zero-WinForms static audit and dotnet test to verify clean integration.

.PARAMETER UpstreamRef
    Git ref to sync from. Defaults to 'upstream/master'.

.PARAMETER UpstreamRemote
    Git remote name to fetch. Defaults to the remote prefix of UpstreamRef (or 'upstream').

.PARAMETER BaseRef
    Optional baseline commit/ref used as the 3-way merge base and checklist start point.
    Defaults to tools/.upstream-sync-state if present, otherwise 'git merge-base HEAD <UpstreamRef>'.

.PARAMETER DryRun
    Preview planned backend file operations and the Functions/ review checklist without
    modifying any files in the working tree.

.PARAMETER SkipFetch
    Skip 'git fetch' (useful for offline runs or after manually fetching upstream).

.PARAMETER SkipTests
    Skip 'dotnet test' after syncing (the zero-WinForms static check still runs).

.PARAMETER ReportPath
    Optional file path to write a Markdown report of the sync summary and upstream
    source/BulkCrapUninstaller/Functions/ diff review checklist.

.PARAMETER Configuration
    Build/test configuration passed to dotnet test. Defaults to 'Release'.

.PARAMETER Platform
    Build/test platform passed to dotnet test. Defaults to 'x64'.

.EXAMPLE
    .\tools\sync-upstream-backend.ps1 -DryRun

.EXAMPLE
    .\tools\sync-upstream-backend.ps1 -UpstreamRef upstream/master -ReportPath bin\upstream-sync-report.md
#>

[CmdletBinding()]
param(
    [string]$UpstreamRef = 'upstream/master',
    [string]$UpstreamRemote = '',
    [string]$BaseRef = '',
    [switch]$DryRun,
    [switch]$SkipFetch,
    [switch]$SkipTests,
    [string]$ReportPath = '',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [ValidateSet('x64', 'ARM64')]
    [string]$Platform = 'x64'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------------------
# Sync Boundary Configuration
# ---------------------------------------------------------------------------

# Whitelisted upstream backend paths (relative to repo root, forward slashes).
$WhitelistedPrefixes = @(
    'source/UninstallTools/',
    'source/KlocTools/',
    'source/HelperTools/',
    'source/BCU-console/',
    'source/StoreAppHelper/',
    'source/SteamHelper/',
    'source/OculusHelper/',
    'source/WinUpdateHelper/',
    'source/ScriptHelper/',
    'source/PortableSettingsProvider/',
    'source/UninstallerAutomatizer/Automation/',
    'source/UninstallerAutomatizer/Extensions/',
    'source/BCU-launcher/'
)

# Deleted WinForms UI folders inside whitelisted paths (never restored or synced).
$ExcludedDirPrefixes = @(
    'source/UninstallTools/Controls/',
    'source/UninstallTools/Dialogs/',
    'source/KlocTools/Controls/',
    'source/KlocTools/Sorters/'
)

# Deleted WinForms files inside whitelisted paths (exact matches, case-insensitive).
$ExcludedExactFiles = @(
    'source/KlocTools/Extensions/BooleanTools.cs',
    'source/KlocTools/Extensions/CheckBoxExtension.cs',
    'source/KlocTools/Extensions/FormsExtensions.cs',
    'source/KlocTools/Extensions/RichTextBoxExtensions.cs',
    'source/KlocTools/Subsystems/FontGrabber.cs',
    'source/KlocTools/Subsystems/GlobalHotkeys.cs',
    'source/KlocTools/Subsystems/HotkeyEntry.cs',
    'source/KlocTools/Subsystems/WindowHoverEventArgs.cs',
    'source/KlocTools/Subsystems/WindowHoverSearcher.cs',
    # PremadeDialogs.cs is replaced locally by a zero-WinForms callback bridge.
    # Upstream edits here are flagged for manual review rather than auto-merged.
    'source/KlocTools/Forms/Tools/PremadeDialogs.cs'
)

# Inside source/KlocTools/Forms/, ONLY Buttons localization resources are retained.
$KlocToolsFormsPrefix = 'source/KlocTools/Forms/'
$KlocToolsFormsKeepPattern = '^source/KlocTools/Forms/Tools/Buttons(\.[A-Za-z0-9-]+)?\.(resx|Designer\.cs)$'

# Upstream backend language .resx files are consolidated locally under source/Languages/<Project>/.
$LanguageResxMappings = @(
    @{ Pattern = '^source/UninstallTools/Properties/(Localisation(?:\.[A-Za-z0-9-]+)?\.resx)$'; TargetDir = 'source/Languages/UninstallTools' },
    @{ Pattern = '^source/KlocTools/Properties/(Localisation(?:\.[A-Za-z0-9-]+)?\.resx)$'; TargetDir = 'source/Languages/KlocTools' },
    @{ Pattern = '^source/KlocTools/Resources/(CommonStrings(?:\.[A-Za-z0-9-]+)?\.resx)$'; TargetDir = 'source/Languages/KlocTools' },
    @{ Pattern = '^source/KlocTools/Properties/(CommonStrings(?:\.[A-Za-z0-9-]+)?\.resx)$'; TargetDir = 'source/Languages/KlocTools' },
    @{ Pattern = '^source/KlocTools/Forms/Tools/(Buttons(?:\.[A-Za-z0-9-]+)?\.resx)$'; TargetDir = 'source/Languages/KlocTools' },
    @{ Pattern = '^source/UninstallerAutomatizer/Properties/(Localization(?:\.[A-Za-z0-9-]+)?\.resx)$'; TargetDir = 'source/Languages/UninstallerAutomatizer' },
    @{ Pattern = '^source/UniversalUninstaller/Properties/(Localisation(?:\.[A-Za-z0-9-]+)?\.resx)$'; TargetDir = 'source/Languages/UniversalUninstaller' }
)

# Fork-owned & permanently deleted top-level paths (hard guard: never modified).
$NeverTouchPrefixes = @(
    'source/BulkCrapUninstaller.Application/',
    'source/BulkCrapUninstaller.WinUI/',
    'source/BulkCrapUninstallerTests/',
    'source/Languages/Application/',
    'source/BulkCrapUninstaller/',
    'source/ObjectListView/',
    'source/NBug_custom/',
    'source/NetSettingBinder/',
    'source/SimpleTreeMapTests/'
)

# Locally adapted backend files inside the whitelist (3-way merged, highlighted in summary).
$LocallyAdaptedBackendFiles = @(
    'source/UninstallTools/UninstallTools.csproj',
    'source/KlocTools/KlocTools.csproj',
    'source/KlocTools/Tools/SleepControls.cs',
    'source/KlocTools/Tools/WindowsTools.cs',
    'source/PortableSettingsProvider/PortableSettingsProvider.cs',
    'source/BCU-launcher/BCU-launcher.rc',
    'source/BCU-launcher/BCU-launcher.vcxproj'
)

$UpstreamFunctionsPrefix = 'source/BulkCrapUninstaller/Functions/'

# Exact zero-WinForms static check regex from the architecture verification plan.
$ZeroWinFormsPattern = 'System\.Windows\.Forms|UseWindowsForms|BrightIdeasSoftware|ObjectListView|NBug|NetSettingBinder'

# Binary file extensions where text 3-way merge should not be attempted.
$BinaryExtensions = @(
    '.ico', '.png', '.jpg', '.jpeg', '.bmp', '.gif', '.cur', '.exe', '.dll',
    '.pdb', '.lib', '.bin', '.zip', '.7z', '.diagcab', '.snk', '.pfx'
)

# ---------------------------------------------------------------------------
# Process & Git Helpers (Windows PowerShell 5.1 safe)
# ---------------------------------------------------------------------------

function Format-ProcessArguments {
    param([string[]]$Arguments)
    $escaped = New-Object System.Collections.Generic.List[string]
    foreach ($arg in $Arguments) {
        if ($null -eq $arg) {
            $escaped.Add('""')
            continue
        }
        if ($arg.Length -eq 0) {
            $escaped.Add('""')
        }
        elseif ($arg -match '[\s"]') {
            $q = $arg -replace '(\\*)"', '$1$1\"'
            $q = $q -replace '(\\+)$', '$1$1'
            $escaped.Add('"' + $q + '"')
        }
        else {
            $escaped.Add($arg)
        }
    }
    return ($escaped -join ' ')
}

function Invoke-ExternalCommand {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [string[]]$Arguments = @(),
        [Parameter(Mandatory = $true)][string]$WorkingDirectory
    )

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FilePath
    $psi.Arguments = Format-ProcessArguments -Arguments $Arguments
    $psi.WorkingDirectory = $WorkingDirectory
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
    $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8
    $psi.CreateNoWindow = $true

    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    [void]$proc.Start()

    $stdoutTask = $proc.StandardOutput.ReadToEndAsync()
    $stderrTask = $proc.StandardError.ReadToEndAsync()
    $proc.WaitForExit()

    return [PSCustomObject]@{
        ExitCode = $proc.ExitCode
        StdOut   = $stdoutTask.Result
        StdErr   = $stderrTask.Result
    }
}

function Invoke-Git {
    param(
        [Parameter(Mandatory = $true)][string]$RepoRoot,
        [Parameter(Mandatory = $true)][string[]]$Arguments
    )
    return Invoke-ExternalCommand -FilePath 'git' -Arguments $Arguments -WorkingDirectory $RepoRoot
}

function Export-GitBlob {
    param(
        [Parameter(Mandatory = $true)][string]$RepoRoot,
        [Parameter(Mandatory = $true)][string]$ObjectSpec,
        [Parameter(Mandatory = $true)][string]$DestinationPath
    )

    $parentDir = Split-Path -Parent $DestinationPath
    if ($parentDir -and -not (Test-Path -LiteralPath $parentDir)) {
        [void](New-Item -ItemType Directory -Path $parentDir -Force)
    }

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'git'
    $psi.Arguments = Format-ProcessArguments -Arguments @('cat-file', 'blob', $ObjectSpec)
    $psi.WorkingDirectory = $RepoRoot
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true

    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    [void]$proc.Start()

    $stderrTask = $proc.StandardError.ReadToEndAsync()
    $fs = [System.IO.File]::Open($DestinationPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
    try {
        $proc.StandardOutput.BaseStream.CopyTo($fs)
    }
    finally {
        $fs.Close()
    }

    $proc.WaitForExit()
    if ($proc.ExitCode -ne 0) {
        if (Test-Path -LiteralPath $DestinationPath) {
            Remove-Item -LiteralPath $DestinationPath -Force -ErrorAction SilentlyContinue
        }
        throw "Failed to export git blob '$ObjectSpec': $($stderrTask.Result.Trim())"
    }
}

function Test-FilesIdentical {
    param(
        [Parameter(Mandatory = $true)][string]$PathA,
        [Parameter(Mandatory = $true)][string]$PathB
    )
    if (-not (Test-Path -LiteralPath $PathA) -or -not (Test-Path -LiteralPath $PathB)) {
        return $false
    }
    $hashA = (Get-FileHash -LiteralPath $PathA -Algorithm SHA256).Hash
    $hashB = (Get-FileHash -LiteralPath $PathB -Algorithm SHA256).Hash
    return ($hashA -eq $hashB)
}

function Test-IsBinaryPath {
    param([string]$RelativePath)
    $ext = [System.IO.Path]::GetExtension($RelativePath).ToLowerInvariant()
    return ($BinaryExtensions -contains $ext)
}

# ---------------------------------------------------------------------------
# Path Classification Helpers
# ---------------------------------------------------------------------------

function Test-StartsWithAny {
    param(
        [string]$Value,
        [string[]]$Prefixes
    )
    foreach ($prefix in $Prefixes) {
        if ($Value.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
            return $true
        }
    }
    return $false
}

function Test-EqualsAny {
    param(
        [string]$Value,
        [string[]]$Items
    )
    foreach ($item in $Items) {
        if ([string]::Equals($Value, $item, [System.StringComparison]::OrdinalIgnoreCase)) {
            return $true
        }
    }
    return $false
}

function Resolve-LocalSyncPath {
    param([string]$UpstreamRelativePath)

    $norm = $UpstreamRelativePath -replace '\\', '/'
    foreach ($mapping in $LanguageResxMappings) {
        if ($norm -match $mapping.Pattern) {
            return [PSCustomObject]@{
                LocalPath  = "$($mapping.TargetDir)/$($Matches[1])"
                IsRemapped = $true
            }
        }
    }

    return [PSCustomObject]@{
        LocalPath  = $norm
        IsRemapped = $false
    }
}

function Get-PathClassification {
    param([string]$RelativePath)

    $norm = $RelativePath -replace '\\', '/'

    # Upstream Functions/ changes always produce a manual review checklist item.
    if ($norm.StartsWith($UpstreamFunctionsPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        return 'UpstreamFunctions'
    }

    # Hard guard: never touch fork-owned or deleted legacy projects.
    if (Test-StartsWithAny -Value $norm -Prefixes $NeverTouchPrefixes) {
        return 'ExcludedLegacyOrOwned'
    }

    # Remapped upstream backend language .resx files always sync into source/Languages/<Project>/.
    $resolved = Resolve-LocalSyncPath -UpstreamRelativePath $norm
    if ($resolved.IsRemapped) {
        return 'SyncBackend'
    }

    # Only sync paths within the explicit backend whitelist.
    if (-not (Test-StartsWithAny -Value $norm -Prefixes $WhitelistedPrefixes)) {
        return 'OtherManualReview'
    }

    # Exclude deleted WinForms subdirectories within whitelisted projects.
    if (Test-StartsWithAny -Value $norm -Prefixes $ExcludedDirPrefixes) {
        return 'ExcludedWinFormsUi'
    }

    # Inside KlocTools/Forms/, exclude everything except Buttons localization resources.
    if ($norm.StartsWith($KlocToolsFormsPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        if ($norm -notmatch $KlocToolsFormsKeepPattern) {
            return 'ExcludedWinFormsUi'
        }
    }

    # Exclude deleted WinForms-only files and locally replaced bridge files.
    if (Test-EqualsAny -Value $norm -Items $ExcludedExactFiles) {
        if ([string]::Equals($norm, 'source/KlocTools/Forms/Tools/PremadeDialogs.cs', [System.StringComparison]::OrdinalIgnoreCase)) {
            return 'OtherManualReview'
        }
        return 'ExcludedWinFormsUi'
    }

    return 'SyncBackend'
}

function Get-ApplicationMappingTarget {
    param([string]$FunctionsRelativePath)

    $sub = $FunctionsRelativePath.Substring($UpstreamFunctionsPrefix.Length)
    $subLower = $sub.ToLowerInvariant()

    if ($subLower -like 'appuninstaller*') {
        return 'source/BulkCrapUninstaller.Application/Services/UninstallWorkflowService.cs (and ProcessInspectorService / JunkCleanupService)'
    }
    if ($subLower -like 'apppropertiesgatherer*') {
        return 'source/BulkCrapUninstaller.Application/Services/AppPropertiesService.cs'
    }
    if ($subLower -like 'applicationlist/certificatecache*' -or $subLower -like 'applicationlist/uninstallerlistpostprocesser*') {
        return 'source/BulkCrapUninstaller.Application/Services/CertificateVerificationService.cs'
    }
    if ($subLower -like 'applicationlist/uninstallerlistconfigurator*') {
        return 'source/BulkCrapUninstaller.Application/Services/ApplicationFilterService.cs'
    }
    if ($subLower -like 'applicationlist/listviewdelegates*' -or $subLower -like 'applicationlist/applicationlistconstants*') {
        return 'source/BulkCrapUninstaller.Application/Services/ApplicationPresentationMapper.cs'
    }
    if ($subLower -like 'ratings/*') {
        return '(Removed in Fluent Uninstaller - ignore upstream rating changes)'
    }
    if ($subLower -like 'tracking/*') {
        return 'source/BulkCrapUninstaller.Application/Services/UpdateCheckService.cs'
    }
    if ($subLower -like 'cultureconfigurator*') {
        return 'source/BulkCrapUninstaller.Application/Localization/LocalizationService.cs'
    }
    if ($subLower -like 'onlinesearchtools*' -or $subLower -like 'startupargumenttools*') {
        return 'source/BulkCrapUninstaller.Application/Services/ExportService.cs (or OnlineSearchTools / StartupArgumentTools)'
    }
    if ($subLower -like 'messageboxes*') {
        return 'source/BulkCrapUninstaller.Application/Abstractions/IDialogService.cs (and WinUI DialogService)'
    }
    if ($subLower -like 'systemrestore*') {
        return 'source/BulkCrapUninstaller.Application/Services/UninstallWorkflowService.cs'
    }

    return 'source/BulkCrapUninstaller.Application/ (review and port applicable pure logic)'
}

# ---------------------------------------------------------------------------
# Verification Helpers
# ---------------------------------------------------------------------------

function Invoke-ZeroWinFormsCheck {
    param([Parameter(Mandatory = $true)][string]$RepoRoot)

    $sourceRoot = Join-Path $RepoRoot 'source'
    $hits = New-Object System.Collections.Generic.List[object]

    $allowedExtensions = @('.cs', '.csproj', '.props')
    $files = Get-ChildItem -LiteralPath $sourceRoot -Recurse -File |
        Where-Object {
            ($allowedExtensions -contains $_.Extension.ToLowerInvariant()) -and
            ($_.FullName -notmatch '[\\/](obj|bin)[\\/]')
        }

    foreach ($file in $files) {
        $matches = Select-String -LiteralPath $file.FullName -Pattern $ZeroWinFormsPattern -AllMatches
        if ($matches) {
            foreach ($m in $matches) {
                $relPath = $file.FullName.Substring($RepoRoot.Length + 1) -replace '\\', '/'
                $hits.Add([PSCustomObject]@{
                    File       = $relPath
                    LineNumber = $m.LineNumber
                    Line       = $m.Line.Trim()
                })
            }
        }
    }

    return $hits.ToArray()
}

function Find-VsMSBuild {
    $progFilesX86 = ${env:ProgramFiles(x86)}
    if ($progFilesX86) {
        $vswhere = Join-Path $progFilesX86 'Microsoft Visual Studio\Installer\vswhere.exe'
        if (Test-Path -LiteralPath $vswhere) {
            foreach ($pattern in @('MSBuild\**\Bin\amd64\MSBuild.exe', 'MSBuild\**\Bin\MSBuild.exe')) {
                $res = Invoke-ExternalCommand -FilePath $vswhere -Arguments @(
                    '-latest', '-products', '*', '-requires', 'Microsoft.Component.MSBuild',
                    '-find', $pattern
                ) -WorkingDirectory $env:TEMP
                if ($res.ExitCode -eq 0 -and -not [string]::IsNullOrWhiteSpace($res.StdOut)) {
                    $firstLine = ($res.StdOut.Trim() -split "`r?`n")[0].Trim()
                    if ($firstLine -and (Test-Path -LiteralPath $firstLine)) {
                        return $firstLine
                    }
                }
            }
        }
    }

    $msbuildCmd = Get-Command msbuild -ErrorAction SilentlyContinue
    if ($msbuildCmd -and $msbuildCmd.Source) {
        return $msbuildCmd.Source
    }

    return $null
}

# ---------------------------------------------------------------------------
# Main Execution
# ---------------------------------------------------------------------------

Write-Host '=== Fluent Uninstaller (FU): Optional Upstream Backend Sync ===' -ForegroundColor Cyan

# 1. Resolve repository root and check git availability
$gitCmd = Get-Command git -ErrorAction SilentlyContinue
if (-not $gitCmd) {
    Write-Error 'git was not found on PATH. Install Git for Windows and retry.'
    exit 1
}

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$candidateRoot = Split-Path -Parent $scriptDir
$topLevelRes = Invoke-Git -RepoRoot $candidateRoot -Arguments @('rev-parse', '--show-toplevel')
if ($topLevelRes.ExitCode -ne 0) {
    Write-Error "Could not locate git repository root from '$candidateRoot': $($topLevelRes.StdErr.Trim())"
    exit 1
}
$RepoRoot = [System.IO.Path]::GetFullPath($topLevelRes.StdOut.Trim())
Write-Host "Repository root : $RepoRoot"
Write-Host "Upstream ref    : $UpstreamRef"
if ($DryRun) {
    Write-Host 'Mode            : DRY RUN (no files will be modified)' -ForegroundColor Yellow
}
else {
    Write-Host 'Mode            : APPLY (selective 3-way merge)' -ForegroundColor Green
}

# 2. Enforce clean working tree when applying changes
if (-not $DryRun) {
    $statusRes = Invoke-Git -RepoRoot $RepoRoot -Arguments @('status', '--porcelain', '--untracked-files=no')
    if ($statusRes.ExitCode -ne 0) {
        Write-Error "git status failed: $($statusRes.StdErr.Trim())"
        exit 1
    }
    if (-not [string]::IsNullOrWhiteSpace($statusRes.StdOut)) {
        Write-Host ''
        Write-Host 'ERROR: Working tree has uncommitted tracked changes.' -ForegroundColor Red
        Write-Host 'Commit or stash your changes before running a live sync, or re-run with -DryRun.' -ForegroundColor Yellow
        Write-Host $statusRes.StdOut.Trim()
        exit 1
    }
}

# 3. Fetch upstream (with Schannel fallback note / retry on SSL failure)
if ([string]::IsNullOrWhiteSpace($UpstreamRemote)) {
    if ($UpstreamRef -match '^([^/]+)/.+$') {
        $UpstreamRemote = $Matches[1]
    }
    else {
        $UpstreamRemote = 'upstream'
    }
}

if (-not $SkipFetch) {
    $remoteCheck = Invoke-Git -RepoRoot $RepoRoot -Arguments @('remote', 'get-url', $UpstreamRemote)
    if ($remoteCheck.ExitCode -ne 0) {
        Write-Host ''
        Write-Host "ERROR: Git remote '$UpstreamRemote' is not configured." -ForegroundColor Red
        Write-Host 'Add it first with:' -ForegroundColor Yellow
        Write-Host '  git remote add upstream https://github.com/BCUninstaller/Bulk-Crap-Uninstaller.git'
        exit 1
    }

    Write-Host ''
    Write-Host "[1/5] Fetching remote '$UpstreamRemote' ($($remoteCheck.StdOut.Trim()))..." -ForegroundColor Cyan
    $fetchRes = Invoke-Git -RepoRoot $RepoRoot -Arguments @('fetch', $UpstreamRemote)
    if ($fetchRes.ExitCode -ne 0) {
        $errText = $fetchRes.StdErr.Trim()
        Write-Warning "Initial 'git fetch $UpstreamRemote' failed: $errText"

        if ($errText -match 'SSL|TLS|certificate|schannel|unable to get local issuer|CRYPT_E_REVOCATION|OpenSSL') {
            Write-Host 'Detected SSL/TLS error. Retrying with Windows Schannel backend (-c http.sslBackend=schannel)...' -ForegroundColor Yellow
            Write-Host 'Tip: To make this permanent on Windows, run: git config http.sslBackend schannel' -ForegroundColor DarkGray
            $fetchRes = Invoke-Git -RepoRoot $RepoRoot -Arguments @('-c', 'http.sslBackend=schannel', 'fetch', $UpstreamRemote)
        }

        if ($fetchRes.ExitCode -ne 0) {
            Write-Host ''
            Write-Host "ERROR: Failed to fetch '$UpstreamRemote'." -ForegroundColor Red
            Write-Host $fetchRes.StdErr.Trim()
            Write-Host ''
            Write-Host 'Troubleshooting:' -ForegroundColor Yellow
            Write-Host "  - If behind a corporate proxy or Windows TLS inspection, try:"
            Write-Host "      git -c http.sslBackend=schannel fetch $UpstreamRemote"
            Write-Host "  - If already fetched locally, re-run with -SkipFetch."
            exit 1
        }
    }
    Write-Host "Fetched '$UpstreamRemote' successfully." -ForegroundColor Green
}
else {
    Write-Host ''
    Write-Host '[1/5] Skipping git fetch (-SkipFetch specified).' -ForegroundColor DarkGray
}

# 4. Resolve upstream commit and baseline commit
$upstreamShaRes = Invoke-Git -RepoRoot $RepoRoot -Arguments @('rev-parse', '--verify', "$UpstreamRef^{commit}")
if ($upstreamShaRes.ExitCode -ne 0) {
    Write-Host ''
    Write-Host "ERROR: Could not resolve upstream ref '$UpstreamRef'." -ForegroundColor Red
    Write-Host 'Run without -SkipFetch, or verify the branch name (default: upstream/master).' -ForegroundColor Yellow
    exit 1
}
$upstreamSha = $upstreamShaRes.StdOut.Trim()
$upstreamShort = $upstreamSha.Substring(0, 8)

$stateFile = Join-Path (Join-Path $RepoRoot 'tools') '.upstream-sync-state'
$baseSource = ''

if (-not [string]::IsNullOrWhiteSpace($BaseRef)) {
    $baseRes = Invoke-Git -RepoRoot $RepoRoot -Arguments @('rev-parse', '--verify', "$BaseRef^{commit}")
    if ($baseRes.ExitCode -ne 0) {
        Write-Error "Could not resolve -BaseRef '$BaseRef': $($baseRes.StdErr.Trim())"
        exit 1
    }
    $baseSha = $baseRes.StdOut.Trim()
    $baseSource = "-BaseRef ($BaseRef)"
}
elseif (Test-Path -LiteralPath $stateFile) {
    $recorded = (Get-Content -LiteralPath $stateFile -Raw).Trim()
    $baseRes = Invoke-Git -RepoRoot $RepoRoot -Arguments @('rev-parse', '--verify', "$recorded^{commit}")
    if ($baseRes.ExitCode -eq 0) {
        $baseSha = $baseRes.StdOut.Trim()
        $baseSource = 'tools/.upstream-sync-state'
    }
    else {
        Write-Warning "Recorded state commit '$recorded' in tools/.upstream-sync-state was not found; falling back to git merge-base."
        $mbRes = Invoke-Git -RepoRoot $RepoRoot -Arguments @('merge-base', 'HEAD', $upstreamSha)
        if ($mbRes.ExitCode -ne 0) {
            Write-Error "Could not compute git merge-base HEAD $UpstreamRef. Provide -BaseRef explicitly."
            exit 1
        }
        $baseSha = $mbRes.StdOut.Trim()
        $baseSource = 'git merge-base'
    }
}
else {
    $mbRes = Invoke-Git -RepoRoot $RepoRoot -Arguments @('merge-base', 'HEAD', $upstreamSha)
    if ($mbRes.ExitCode -ne 0) {
        Write-Error "Could not compute git merge-base HEAD $UpstreamRef. Provide -BaseRef explicitly."
        exit 1
    }
    $baseSha = $mbRes.StdOut.Trim()
    $baseSource = 'git merge-base'
}
$baseShort = $baseSha.Substring(0, 8)

Write-Host ''
Write-Host "[2/5] Computing upstream diff ($baseShort..$upstreamShort via $baseSource)..." -ForegroundColor Cyan

$syncEntries = New-Object System.Collections.Generic.List[object]
$excludedUiEntries = New-Object System.Collections.Generic.List[object]
$excludedLegacyEntries = New-Object System.Collections.Generic.List[object]
$functionsEntries = New-Object System.Collections.Generic.List[object]
$otherManualEntries = New-Object System.Collections.Generic.List[object]

if ($baseSha -ne $upstreamSha) {
    $diffRes = Invoke-Git -RepoRoot $RepoRoot -Arguments @('diff', '--name-status', '--no-renames', $baseSha, $upstreamSha)
    if ($diffRes.ExitCode -ne 0) {
        Write-Error "git diff failed: $($diffRes.StdErr.Trim())"
        exit 1
    }

    $lines = $diffRes.StdOut -split "`r?`n"
    foreach ($line in $lines) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $parts = $line -split "`t", 2
        if ($parts.Count -lt 2) { continue }
        $status = $parts[0].Trim()
        $relPath = ($parts[1].Trim()) -replace '\\', '/'

        $entry = [PSCustomObject]@{
            Status = $status
            Path   = $relPath
        }

        $cls = Get-PathClassification -RelativePath $relPath
        switch ($cls) {
            'SyncBackend'           { $syncEntries.Add($entry) }
            'ExcludedWinFormsUi'    { $excludedUiEntries.Add($entry) }
            'ExcludedLegacyOrOwned' { $excludedLegacyEntries.Add($entry) }
            'UpstreamFunctions'     { $functionsEntries.Add($entry) }
            'OtherManualReview'     { $otherManualEntries.Add($entry) }
        }
    }
}

Write-Host ("  Whitelisted backend changes : {0}" -f $syncEntries.Count)
Write-Host ("  Upstream Functions/ changes : {0} (manual review checklist)" -f $functionsEntries.Count)
Write-Host ("  Excluded WinForms UI files  : {0} (ignored)" -f $excludedUiEntries.Count)
Write-Host ("  Excluded legacy/owned files : {0} (protected)" -f $excludedLegacyEntries.Count)
Write-Host ("  Other upstream files        : {0} (informational only)" -f $otherManualEntries.Count)

# 5. Selectively 3-way merge whitelisted backend files
Write-Host ''
Write-Host '[3/5] Processing whitelisted backend files...' -ForegroundColor Cyan

$appliedFiles = New-Object System.Collections.Generic.List[string]
$skippedFiles = New-Object System.Collections.Generic.List[string]
$conflictedFiles = New-Object System.Collections.Generic.List[string]
$adaptedTouched = New-Object System.Collections.Generic.List[string]

$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("bcu-upstream-sync-" + [System.Guid]::NewGuid().ToString('N'))

try {
    if (-not $DryRun -and $syncEntries.Count -gt 0) {
        [void](New-Item -ItemType Directory -Path $tempDir -Force)
    }

    foreach ($entry in $syncEntries) {
        $upstreamRelPath = $entry.Path
        $status = $entry.Status
        $resolvedTarget = Resolve-LocalSyncPath -UpstreamRelativePath $upstreamRelPath
        $localRelPath = $resolvedTarget.LocalPath
        $displayPath = if ($resolvedTarget.IsRemapped) { "$upstreamRelPath -> $localRelPath" } else { $localRelPath }
        $localFullPath = Join-Path $RepoRoot ($localRelPath -replace '/', '\')
        $existsLocally = Test-Path -LiteralPath $localFullPath
        $isAdapted = Test-EqualsAny -Value $upstreamRelPath -Items $LocallyAdaptedBackendFiles

        if ($isAdapted) {
            $adaptedTouched.Add($upstreamRelPath)
        }

        if ($DryRun) {
            $actionTag = switch ($status) {
                'A' { if ($existsLocally) { 'MERGE-ADD' } else { 'ADD' } }
                'M' { if ($existsLocally) { '3WAY-MERGE' } else { 'SKIP (deleted locally)' } }
                'D' { if ($existsLocally) { 'DELETE-IF-CLEAN' } else { 'NO-OP (already absent)' } }
                default { $status }
            }
            $note = if ($isAdapted) { ' [locally adapted - inspect diff]' } else { '' }
            Write-Host ("  [DRY-RUN] {0,-22} {1}{2}" -f $actionTag, $displayPath, $note)
            continue
        }

        switch ($status) {
            'A' {
                if (-not $existsLocally) {
                    Export-GitBlob -RepoRoot $RepoRoot -ObjectSpec "$upstreamSha`:$upstreamRelPath" -DestinationPath $localFullPath
                    $appliedFiles.Add("A  $displayPath")
                    Write-Host "  [ADD]      $displayPath" -ForegroundColor Green
                }
                elseif (Test-IsBinaryPath -RelativePath $localRelPath) {
                    $conflictedFiles.Add("$displayPath (binary file added both locally and upstream)")
                    Write-Warning "  [CONFLICT] $displayPath (binary file exists both locally and upstream; left untouched)"
                }
                else {
                    $emptyBase = Join-Path $tempDir 'empty.base'
                    [System.IO.File]::WriteAllBytes($emptyBase, @())
                    $upstreamTmp = Join-Path $tempDir 'upstream.tmp'
                    Export-GitBlob -RepoRoot $RepoRoot -ObjectSpec "$upstreamSha`:$upstreamRelPath" -DestinationPath $upstreamTmp
                    $mergeRes = Invoke-Git -RepoRoot $RepoRoot -Arguments @(
                        'merge-file',
                        '-L', 'HEAD (local)',
                        '-L', 'empty base',
                        '-L', "$UpstreamRef ($upstreamShort)",
                        $localFullPath, $emptyBase, $upstreamTmp
                    )
                    if ($mergeRes.ExitCode -eq 0) {
                        $appliedFiles.Add("M  $displayPath")
                        Write-Host "  [MERGED]   $displayPath" -ForegroundColor Green
                    }
                    else {
                        $conflictedFiles.Add($displayPath)
                        Write-Warning "  [CONFLICT] $displayPath (resolve conflict markers manually)"
                    }
                }
            }
            'M' {
                if (-not $existsLocally) {
                    $skippedFiles.Add("$displayPath (deleted locally; skipped to avoid resurrecting removed file)")
                    Write-Host "  [SKIP]     $displayPath (deleted locally)" -ForegroundColor Yellow
                }
                elseif (Test-IsBinaryPath -RelativePath $localRelPath) {
                    $baseTmp = Join-Path $tempDir 'base.bin'
                    $upstreamTmp = Join-Path $tempDir 'upstream.bin'
                    Export-GitBlob -RepoRoot $RepoRoot -ObjectSpec "$baseSha`:$upstreamRelPath" -DestinationPath $baseTmp
                    Export-GitBlob -RepoRoot $RepoRoot -ObjectSpec "$upstreamSha`:$upstreamRelPath" -DestinationPath $upstreamTmp

                    if (Test-FilesIdentical -PathA $localFullPath -PathB $baseTmp) {
                        Copy-Item -LiteralPath $upstreamTmp -Destination $localFullPath -Force
                        $appliedFiles.Add("M  $displayPath")
                        Write-Host "  [UPDATED]  $displayPath (binary)" -ForegroundColor Green
                    }
                    elseif (Test-FilesIdentical -PathA $localFullPath -PathB $upstreamTmp) {
                        Write-Host "  [SAME]     $displayPath (binary already matches upstream)" -ForegroundColor DarkGray
                    }
                    else {
                        $conflictedFiles.Add("$displayPath (binary modified both locally and upstream)")
                        Write-Warning "  [CONFLICT] $displayPath (binary modified both locally and upstream; left untouched)"
                    }
                }
                else {
                    $baseTmp = Join-Path $tempDir 'base.tmp'
                    $upstreamTmp = Join-Path $tempDir 'upstream.tmp'
                    Export-GitBlob -RepoRoot $RepoRoot -ObjectSpec "$baseSha`:$upstreamRelPath" -DestinationPath $baseTmp
                    Export-GitBlob -RepoRoot $RepoRoot -ObjectSpec "$upstreamSha`:$upstreamRelPath" -DestinationPath $upstreamTmp

                    $mergeRes = Invoke-Git -RepoRoot $RepoRoot -Arguments @(
                        'merge-file',
                        '-L', 'HEAD (local)',
                        '-L', "base ($baseShort)",
                        '-L', "$UpstreamRef ($upstreamShort)",
                        $localFullPath, $baseTmp, $upstreamTmp
                    )
                    if ($mergeRes.ExitCode -eq 0) {
                        $appliedFiles.Add("M  $displayPath")
                        Write-Host "  [MERGED]   $displayPath" -ForegroundColor Green
                    }
                    elseif ($mergeRes.ExitCode -gt 0) {
                        $conflictedFiles.Add($displayPath)
                        Write-Warning "  [CONFLICT] $displayPath (resolve conflict markers manually)"
                    }
                    else {
                        throw "git merge-file failed for '$displayPath': $($mergeRes.StdErr.Trim())"
                    }
                }
            }
            'D' {
                if (-not $existsLocally) {
                    Write-Host "  [NO-OP]    $displayPath (already absent locally)" -ForegroundColor DarkGray
                }
                else {
                    $baseTmp = Join-Path $tempDir 'base.del'
                    Export-GitBlob -RepoRoot $RepoRoot -ObjectSpec "$baseSha`:$upstreamRelPath" -DestinationPath $baseTmp
                    if (Test-FilesIdentical -PathA $localFullPath -PathB $baseTmp) {
                        Remove-Item -LiteralPath $localFullPath -Force
                        $appliedFiles.Add("D  $displayPath")
                        Write-Host "  [DELETE]   $displayPath" -ForegroundColor Yellow
                    }
                    else {
                        $conflictedFiles.Add("$displayPath (deleted upstream but modified locally)")
                        Write-Warning "  [CONFLICT] $displayPath (deleted upstream, modified locally; kept for manual decision)"
                    }
                }
            }
            default {
                $skippedFiles.Add("$displayPath (unsupported git status '$status')")
                Write-Warning "  [SKIP]     $displayPath (status '$status')"
            }
        }
    }

    if ($syncEntries.Count -eq 0) {
        Write-Host '  No whitelisted backend file changes between baseline and upstream.' -ForegroundColor Green
    }
}
finally {
    if (Test-Path -LiteralPath $tempDir) {
        Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# 6. Build upstream Functions/ diff review checklist for BulkCrapUninstaller.Application
Write-Host ''
Write-Host '[4/5] Checking upstream source/BulkCrapUninstaller/Functions/ commits...' -ForegroundColor Cyan

$reportLines = New-Object System.Collections.Generic.List[string]
$reportLines.Add('# Upstream Backend Sync Report')
$reportLines.Add('')
$reportLines.Add("- **Upstream Ref**: ``$UpstreamRef`` (``$upstreamSha``)")
$reportLines.Add("- **Baseline**: ``$baseSha`` ($baseSource)")
$reportLines.Add("- **Mode**: $(if ($DryRun) { 'DryRun' } else { 'Apply' })")
$reportLines.Add("- **Timestamp**: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')")
$reportLines.Add('')
$reportLines.Add('## Whitelisted Backend Summary')
$reportLines.Add('')
$reportLines.Add("- Whitelisted files changed upstream: **$($syncEntries.Count)**")
$reportLines.Add("- Applied cleanly: **$($appliedFiles.Count)**")
$reportLines.Add("- Skipped: **$($skippedFiles.Count)**")
$reportLines.Add("- Conflicts requiring manual resolution: **$($conflictedFiles.Count)**")
$reportLines.Add('')

if ($adaptedTouched.Count -gt 0) {
    Write-Host '  Note: Upstream touched locally-adapted backend file(s):' -ForegroundColor Yellow
    $reportLines.Add('### Locally-Adapted Backend Files Touched')
    $reportLines.Add('')
    foreach ($f in $adaptedTouched) {
        Write-Host "    - $f" -ForegroundColor Yellow
        $reportLines.Add("- ``$f`` (verify WinForms-free adaptations remain intact)")
    }
    $reportLines.Add('')
}

$reportLines.Add('## Upstream `source/BulkCrapUninstaller/Functions/` Review Checklist')
$reportLines.Add('')

if ($functionsEntries.Count -eq 0) {
    Write-Host '  No new upstream commits touching source/BulkCrapUninstaller/Functions/.' -ForegroundColor Green
    $reportLines.Add('No upstream changes under `source/BulkCrapUninstaller/Functions/` in this range.')
    $reportLines.Add('')
}
else {
    Write-Host "  Found $($functionsEntries.Count) changed file(s) under source/BulkCrapUninstaller/Functions/!" -ForegroundColor Yellow
    Write-Host '  Review and port relevant business logic to source/BulkCrapUninstaller.Application/:' -ForegroundColor Yellow

    $funcLogRes = Invoke-Git -RepoRoot $RepoRoot -Arguments @(
        'log', '--no-merges', '--date=short', '--format=- %h (%ad) %s',
        "$baseSha..$upstreamSha", '--', $UpstreamFunctionsPrefix
    )
    if ($funcLogRes.ExitCode -eq 0 -and -not [string]::IsNullOrWhiteSpace($funcLogRes.StdOut)) {
        Write-Host ''
        Write-Host '  Upstream Commits:' -ForegroundColor White
        $reportLines.Add('### Commits')
        $reportLines.Add('')
        foreach ($cl in ($funcLogRes.StdOut.Trim() -split "`r?`n")) {
            Write-Host "    $cl"
            $reportLines.Add($cl)
        }
        $reportLines.Add('')
    }

    Write-Host ''
    Write-Host '  Diff Review Checklist (Upstream -> BulkCrapUninstaller.Application):' -ForegroundColor White
    $reportLines.Add('### File Mapping Checklist')
    $reportLines.Add('')
    foreach ($fe in $functionsEntries) {
        $target = Get-ApplicationMappingTarget -FunctionsRelativePath $fe.Path
        Write-Host ("    [ ] ({0}) {1}" -f $fe.Status, $fe.Path) -ForegroundColor Yellow
        Write-Host ("        -> {0}" -f $target) -ForegroundColor DarkGray
        $reportLines.Add("- [ ] ``[$($fe.Status)] $($fe.Path)`` -> ``$target``")
    }
    $reportLines.Add('')
    $reportLines.Add('Inspect full upstream diff with:')
    $reportLines.Add('')
    $reportLines.Add('```powershell')
    $reportLines.Add("git diff $baseShort..$upstreamShort -- source/BulkCrapUninstaller/Functions/")
    $reportLines.Add('```')
    $reportLines.Add('')
}

if ($otherManualEntries.Count -gt 0) {
    $reportLines.Add('## Other Upstream Changes (Informational Only - Not Auto-Merged)')
    $reportLines.Add('')
    foreach ($oe in $otherManualEntries) {
        $reportLines.Add("- ``[$($oe.Status)] $($oe.Path)``")
    }
    $reportLines.Add('')
}

if (-not [string]::IsNullOrWhiteSpace($ReportPath)) {
    $resolvedReport = if ([System.IO.Path]::IsPathRooted($ReportPath)) {
        $ReportPath
    }
    else {
        Join-Path $RepoRoot $ReportPath
    }
    $reportDir = Split-Path -Parent $resolvedReport
    if ($reportDir -and -not (Test-Path -LiteralPath $reportDir)) {
        [void](New-Item -ItemType Directory -Path $reportDir -Force)
    }
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($resolvedReport, ($reportLines -join [Environment]::NewLine), $utf8NoBom)
    Write-Host "  Wrote sync checklist report to: $resolvedReport" -ForegroundColor Cyan
}

# 7. Run Zero-WinForms Static Check & dotnet test
Write-Host ''
Write-Host '[5/5] Running verification checks...' -ForegroundColor Cyan

if ($conflictedFiles.Count -gt 0) {
    Write-Host ''
    Write-Host 'SYNC COMPLETED WITH MERGE CONFLICTS:' -ForegroundColor Red
    foreach ($cf in $conflictedFiles) {
        Write-Host "  - $cf" -ForegroundColor Red
    }
    Write-Host ''
    Write-Host 'Resolve the conflicts above, then run:' -ForegroundColor Yellow
    Write-Host "  1. Zero-WinForms check & dotnet test"
    Write-Host "  2. Update tools/.upstream-sync-state to $upstreamSha (if desired) and git commit"
    exit 2
}

Write-Host '  Running zero-WinForms static check across source/ (*.cs, *.csproj, *.props)...'
$winFormsHits = @(Invoke-ZeroWinFormsCheck -RepoRoot $RepoRoot)
if ($winFormsHits.Count -gt 0) {
    Write-Host ("  FAIL: Found {0} forbidden WinForms / legacy GUI reference(s):" -f $winFormsHits.Count) -ForegroundColor Red
    $maxShow = [Math]::Min($winFormsHits.Count, 25)
    for ($i = 0; $i -lt $maxShow; $i++) {
        $h = $winFormsHits[$i]
        Write-Host ("    {0}:{1}: {2}" -f $h.File, $h.LineNumber, $h.Line) -ForegroundColor Red
    }
    if ($winFormsHits.Count -gt $maxShow) {
        Write-Host ("    ... and {0} more." -f ($winFormsHits.Count - $maxShow)) -ForegroundColor Red
    }
    if (-not $DryRun) {
        Write-Host '  Remove all WinForms/legacy references before committing this sync.' -ForegroundColor Yellow
        exit 3
    }
    else {
        Write-Warning '  DryRun observed existing WinForms references in source/ (no files were modified).'
    }
}
else {
    Write-Host '  PASS: Zero WinForms / legacy GUI references found.' -ForegroundColor Green
}

if ($DryRun) {
    Write-Host '  Skipping dotnet test in -DryRun mode.' -ForegroundColor DarkGray
}
elseif ($SkipTests) {
    Write-Host '  Skipping dotnet test (-SkipTests specified).' -ForegroundColor Yellow
}
else {
    $dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $dotnetCmd) {
        Write-Error 'dotnet CLI was not found on PATH. Re-run with -SkipTests or install .NET 8 SDK.'
        exit 1
    }

    $testProj = Join-Path $RepoRoot 'source\BulkCrapUninstallerTests\BulkCrapUninstallerTests.csproj'
    $msbuildPath = Find-VsMSBuild
    if (-not $msbuildPath) {
        Write-Host '  FAIL: Visual Studio MSBuild.exe was not found.' -ForegroundColor Red
        Write-Host '  Note: UninstallTools.csproj includes an upstream <COMReference Include="Scripting">, which requires Visual Studio MSBuild (not .NET Core MSBuild / MSB4803).' -ForegroundColor Yellow
        Write-Host '  Install Visual Studio / Build Tools with MSBuild, or re-run with -SkipTests.' -ForegroundColor Yellow
        exit 1
    }

    Write-Host "  Building test project with MSBuild ($Configuration | $Platform)..."
    Write-Host "    MSBuild: $msbuildPath" -ForegroundColor DarkGray
    $assetsFile = Join-Path (Join-Path (Split-Path -Parent $testProj) 'obj') 'project.assets.json'
    $msbuildArgs = New-Object System.Collections.Generic.List[string]
    $msbuildArgs.Add($testProj)
    if (-not (Test-Path -LiteralPath $assetsFile)) {
        $msbuildArgs.Add('/restore')
    }
    $msbuildArgs.Add('/t:Build')
    $msbuildArgs.Add('/m')
    $msbuildArgs.Add("/p:Configuration=$Configuration")
    $msbuildArgs.Add("/p:Platform=$Platform")
    $msbuildArgs.Add('/verbosity:minimal')
    & $msbuildPath @msbuildArgs
    if ($LASTEXITCODE -ne 0) {
        Write-Host "  FAIL: MSBuild exited with code $LASTEXITCODE." -ForegroundColor Red
        exit $LASTEXITCODE
    }

    Write-Host "  Running dotnet test --no-build ($Configuration | $Platform)..."
    & dotnet test $testProj -c $Configuration -p:Platform=$Platform --no-build
    if ($LASTEXITCODE -ne 0) {
        Write-Host "  FAIL: dotnet test exited with code $LASTEXITCODE." -ForegroundColor Red
        exit $LASTEXITCODE
    }
    Write-Host '  PASS: dotnet test succeeded.' -ForegroundColor Green
}

# Record synced upstream SHA after a clean live sync with upstream advances
if (-not $DryRun -and $baseSha -ne $upstreamSha) {
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($stateFile, ($upstreamSha + [Environment]::NewLine), $utf8NoBom)
    Write-Host "  Updated sync state marker: tools/.upstream-sync-state -> $upstreamShort" -ForegroundColor DarkGray
}

Write-Host ''
if ($DryRun) {
    Write-Host '=== Dry run complete (no files were changed). ===' -ForegroundColor Cyan
}
else {
    Write-Host '=== Upstream backend sync complete! ===' -ForegroundColor Green
    Write-Host 'Next steps:'
    Write-Host '  1. Review changes with: git status; git diff'
    if ($functionsEntries.Count -gt 0) {
        Write-Host '  2. Review the source/BulkCrapUninstaller/Functions/ checklist above and port applicable changes to BulkCrapUninstaller.Application.'
        Write-Host "  3. Commit the sync (recommended message: 'sync: merge upstream backend $upstreamShort')."
    }
    else {
        Write-Host "  2. Commit the sync (recommended message: 'sync: merge upstream backend $upstreamShort')."
    }
}

exit 0
