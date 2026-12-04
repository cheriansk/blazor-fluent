# [NEED-HUMAN-REVIEW]
#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Synchronizes and compares the base template project against a renamed downstream project.

.DESCRIPTION
    Always executed from the Base Template project.
    Takes the path to your renamed downstream project folder (or prompts for it),
    stages a temporary copy of this template into .template-staging,
    translates all namespaces, project files, and folders to match the downstream project's name,
    and then launches Beyond Compare (or runs safe auto-sync).

.PARAMETER TemplateFolder
    Local path to the base template folder (e.g. 'C:\Users\cheri\source\repos\BlazorFluent').

.PARAMETER DownstreamFolder
    Path to the renamed downstream project folder. If omitted, prompts interactively.

.PARAMETER TemplateFolder
    Path to the base template repo. Defaults to the current template repository root.

.PARAMETER DownstreamName
    Downstream project name. Auto-detected from *.slnx in DownstreamFolder if omitted.

.PARAMETER TemplateName
    Base template brand name. Auto-detected from *.slnx in TemplateFolder (defaults to 'BlazorEnterprise').

.PARAMETER Mode
    Sync mode: 'Compare' (default - provides comparison paths), 'StageOnly', or 'AutoApply'.

.PARAMETER LaunchBeyondCompare
    If specified, automatically launches Beyond Compare (BCompare.exe) GUI. Default is false (outputs paths only).

.PARAMETER BeyondCompareExe
    Optional path to BCompare.exe. Auto-detected if omitted.

.PARAMETER Force
    Skips interactive confirmation prompts.

.PARAMETER KeepStaging
    If specified, preserves .template-staging.

.PARAMETER DryRun
    Simulates the operations and displays the file classification report without modifying files.

.EXAMPLE
    pwsh scripts/Sync-UpstreamTemplate.ps1

.EXAMPLE
    pwsh scripts/Sync-UpstreamTemplate.ps1 -DownstreamFolder "C:\Users\cheri\source\repos\AcmePortal"

.EXAMPLE
    pwsh scripts/Sync-UpstreamTemplate.ps1 -DownstreamFolder "C:\Users\cheri\source\repos\AcmePortal" -LaunchBeyondCompare
#>

[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Position = 0, Mandatory = $false, HelpMessage = "Path to the renamed downstream project directory")]
    [string]$DownstreamFolder = "",

    [Parameter(Mandatory = $false, HelpMessage = "Path to base template directory (defaults to current repo)")]
    [string]$TemplateFolder = "",

    [Parameter(Mandatory = $false, HelpMessage = "Downstream project brand name (auto-detected if omitted)")]
    [string]$DownstreamName = "",

    [Parameter(Mandatory = $false, HelpMessage = "Template project brand name (auto-detected if omitted)")]
    [string]$TemplateName = "",

    [Parameter(Mandatory = $false)]
    [ValidateSet("Compare", "BeyondCompare", "StageOnly", "AutoApply")]
    [string]$Mode = "Compare",

    [Parameter(Mandatory = $false, HelpMessage = "Explicitly launch Beyond Compare GUI")]
    [switch]$LaunchBeyondCompare,

    [Parameter(Mandatory = $false, HelpMessage = "Path to BCompare.exe")]
    [string]$BeyondCompareExe = "",

    [Parameter(Mandatory = $false, HelpMessage = "Skip interactive confirmation prompts")]
    [switch]$Force,

    [Parameter(Mandatory = $false)]
    [switch]$KeepStaging,

    [Parameter(Mandatory = $false)]
    [switch]$DryRun,

    [Parameter(Mandatory = $false, HelpMessage = "Generate the delta report without advancing the saved baseline snapshot")]
    [switch]$NoBaselineUpdate
)

$ErrorActionPreference = "Stop"

# --- 1. Resolve Template Folder (Always running from Template Project) ---
if (-not $TemplateFolder) {
    $TemplateFolder = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
} else {
    $TemplateFolder = (Resolve-Path $TemplateFolder).Path
}

Write-Host "======================================================================" -ForegroundColor Cyan
Write-Host "  Template Synchronization Engine (Local Upstream Mirror)" -ForegroundColor Cyan
Write-Host "======================================================================" -ForegroundColor Cyan
Write-Host "  Template Source   : $TemplateFolder" -ForegroundColor DarkGray
Write-Host "  Downstream Target : $DownstreamFolder" -ForegroundColor DarkGray
Write-Host "  Execution Mode    : $Mode" -ForegroundColor Yellow

# --- 2. Auto-Detect Project Brand Names ---
function Get-ProjectNameFromSlnx([string]$folderPath) {
    $slnx = Get-ChildItem -Path $folderPath -Filter "*.slnx" -File -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($slnx) {
        return [System.IO.Path]::GetFileNameWithoutExtension($slnx.Name)
    }
    $sln = Get-ChildItem -Path $folderPath -Filter "*.sln" -File -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($sln) {
        return [System.IO.Path]::GetFileNameWithoutExtension($sln.Name)
    }
    return $null
}

if (-not $TemplateName) {
    $TemplateName = Get-ProjectNameFromSlnx $TemplateFolder
    if (-not $TemplateName) { $TemplateName = "BlazorEnterprise" }
}

# --- 3. Prominent Header ---
Write-Host ""
Write-Host "======================================================================" -ForegroundColor Cyan
Write-Host "       BASE TEMPLATE SYNCHRONIZATION & COMPARISON ENGINE" -ForegroundColor Cyan
Write-Host "======================================================================" -ForegroundColor Cyan
Write-Host "  Running from Base Template Project:" -ForegroundColor DarkGray
Write-Host "    $TemplateFolder ($TemplateName)" -ForegroundColor White
Write-Host ""
Write-Host "  [!] NOTICE: This tool will stage a temporary mirror of this template," -ForegroundColor Yellow
Write-Host "      translate all namespaces and folder names to match your downstream" -ForegroundColor Yellow
Write-Host "      renamed project, and open a 1:1 noise-free comparison in Beyond Compare." -ForegroundColor Yellow
Write-Host "======================================================================" -ForegroundColor Cyan
Write-Host ""

# --- 4. Prompt for Downstream Project Folder if not supplied ---
while (-not $DownstreamFolder -or -not (Test-Path $DownstreamFolder -PathType Container)) {
    if ($DownstreamFolder) {
        Write-Host "  Directory not found: '$DownstreamFolder'" -ForegroundColor Red
    }
    $DownstreamFolder = Read-Host "  Enter the folder path of the renamed downstream project"
    if (-not $DownstreamFolder) {
        Write-Host "  Aborted: Downstream project folder is required." -ForegroundColor Yellow
        exit 0
    }
}

$DownstreamFolder = (Resolve-Path $DownstreamFolder).Path

if ($DownstreamFolder -eq $TemplateFolder) {
    Write-Host "  ERROR: Downstream project cannot be the same as the base template directory!" -ForegroundColor Red
    Write-Host "  Please enter the path to the cloned/renamed project." -ForegroundColor Red
    exit 1
}

if (-not $DownstreamName) {
    $DownstreamName = Get-ProjectNameFromSlnx $DownstreamFolder
    if (-not $DownstreamName) {
        $DownstreamName = [System.IO.Path]::GetFileName($DownstreamFolder)
}
}

# --- 5. Display Configuration Summary & Ask Confirmation ---
Write-Host ""
Write-Host "  Sync & Compare Configuration:" -ForegroundColor Cyan
Write-Host "    Base Template (Source) : $TemplateFolder ($TemplateName)" -ForegroundColor DarkGray
Write-Host "    Renamed Target         : $DownstreamFolder ($DownstreamName)" -ForegroundColor DarkGray
Write-Host "    Execution Mode         : $Mode" -ForegroundColor Yellow
Write-Host ""

if (-not $Force -and -not $DryRun) {
    $confirm = Read-Host "  Do you want to continue? [Y/n] (default: Y)"
    if ($confirm -and $confirm.Trim().ToLowerInvariant() -notin @("y", "yes")) {
        Write-Host "  Operation cancelled by user." -ForegroundColor Yellow
        exit 0
    }
    Write-Host ""
}

# --- 6. Clean Up Any Stale Downstream Staging Workspace ---
$downstreamStaging = Join-Path $DownstreamFolder ".template-staging"
if (Test-Path $downstreamStaging) {
    Write-Host "==> Cleaning stale .template-staging found in downstream project: $downstreamStaging" -ForegroundColor Yellow
    Remove-Item -Path $downstreamStaging -Recurse -Force -ErrorAction SilentlyContinue
}

# --- 7. Prepare Staging Workspace inside Template Project ---
$stagingDir = Join-Path $TemplateFolder ".template-staging"
if (Test-Path $stagingDir) {
    Write-Host "==> Cleaning prior staging workspace: $stagingDir" -ForegroundColor DarkGray
    Remove-Item -Path $stagingDir -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "==> Creating fresh staging directory..." -ForegroundColor Cyan
New-Item -ItemType Directory -Path $stagingDir -Force | Out-Null

$excludeFolders = @(".git", ".vs", ".template-staging", ".template-sync-state", "bin", "obj", "artifacts", "TestResults", "dist", "node_modules")

# --- 7b. Base-Template SHA-256 Baseline Snapshot & Delta Report ---
$syncStateDir = Join-Path $TemplateFolder ".template-sync-state"
if (-not (Test-Path $syncStateDir)) {
    New-Item -ItemType Directory -Path $syncStateDir -Force | Out-Null
}

$safeDownstreamKey = ($DownstreamName -replace '[^a-zA-Z0-9_\-]', '_')
$baselinePath = Join-Path $syncStateDir "baseline-$safeDownstreamKey.json"
$runTimestampUtc = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
$fileStamp = (Get-Date).ToString("yyyyMMdd-HHmmss")

Write-Host "==> Scanning base template files for SHA-256 delta report..." -ForegroundColor Cyan
$currentBaseHashes = [ordered]@{}
$baseFiles = Get-ChildItem -Path $TemplateFolder -Recurse -File -Force -ErrorAction SilentlyContinue | Where-Object {
    $rel = $_.FullName.Substring($TemplateFolder.Length + 1)
    $segments = $rel -split '[\\/]'
    $excluded = $false
    foreach ($seg in $segments) {
        if ($excludeFolders -contains $seg) { $excluded = $true; break }
    }
    -not $excluded
}

$shaBase = [System.Security.Cryptography.SHA256]::Create()
foreach ($bf in $baseFiles) {
    $rel = $bf.FullName.Substring($TemplateFolder.Length + 1)
    $bytes = [System.IO.File]::ReadAllBytes($bf.FullName)
    $currentBaseHashes[$rel] = [System.BitConverter]::ToString($shaBase.ComputeHash($bytes)).Replace("-", "")
}
$shaBase.Dispose()

$previousBaseHashes = @{}
$previousRunAtUtc = "None (First Run)"
$isFirstBaseline = $true

if (Test-Path $baselinePath) {
    try {
        $prevJson = Get-Content -Path $baselinePath -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($prevJson.runAtUtc) { $previousRunAtUtc = $prevJson.runAtUtc }
        if ($prevJson.files) {
            foreach ($p in $prevJson.files.PSObject.Properties) {
                $previousBaseHashes[$p.Name] = [string]$p.Value
            }
            $isFirstBaseline = $false
        }
    } catch {
        Write-Host "  WARNING: Could not parse prior baseline '$baselinePath'. Treating as first run." -ForegroundColor Yellow
    }
}

$baseAdded = [System.Collections.Generic.List[string]]::new()
$baseModified = [System.Collections.Generic.List[string]]::new()
$baseDeleted = [System.Collections.Generic.List[string]]::new()

if ($isFirstBaseline) {
    foreach ($k in $currentBaseHashes.Keys) { $baseAdded.Add($k) }
} else {
    foreach ($k in $currentBaseHashes.Keys) {
        if (-not $previousBaseHashes.ContainsKey($k)) {
            $baseAdded.Add($k)
        } elseif ($previousBaseHashes[$k] -ne $currentBaseHashes[$k]) {
            $baseModified.Add($k)
        }
    }
    foreach ($k in $previousBaseHashes.Keys) {
        if (-not $currentBaseHashes.Contains($k)) {
            $baseDeleted.Add($k)
        }
    }
}

function Get-TranslatedRelativePath([string]$relPath, [string]$oldBrand, [string]$newBrand) {
    if ([string]::IsNullOrWhiteSpace($oldBrand) -or [string]::IsNullOrWhiteSpace($newBrand) -or $oldBrand -eq $newBrand) {
        return $relPath
    }
    return $relPath.Replace($oldBrand, $newBrand)
}

$reportLines = [System.Collections.Generic.List[string]]::new()
$reportLines.Add("# Upstream Base Template Delta Report ($TemplateName -> $DownstreamName)")
$reportLines.Add("")
$reportLines.Add("- **Current Run (UTC)**: $runTimestampUtc")
$reportLines.Add("- **Previous Baseline (UTC)**: $previousRunAtUtc")
$reportLines.Add("- **Base Template**: ``$TemplateFolder``")
$reportLines.Add("- **Downstream Target**: ``$DownstreamFolder``")
$reportLines.Add("- **Staging Mirror**: ``$stagingDir``")
$reportLines.Add("")
$reportLines.Add("## Summary")
$reportLines.Add("| Category | Count |")
$reportLines.Add("| :--- | :---: |")
$reportLines.Add("| Added in Base Template | $($baseAdded.Count) |")
$reportLines.Add("| Modified in Base Template | $($baseModified.Count) |")
$reportLines.Add("| Deleted from Base Template | $($baseDeleted.Count) |")
$reportLines.Add("")

if ($baseModified.Count -gt 0) {
    $reportLines.Add("## Modified in Base Template ($($baseModified.Count))")
    $reportLines.Add("| Base Template Path | Translated Downstream Path |")
    $reportLines.Add("| :--- | :--- |")
    foreach ($p in ($baseModified | Sort-Object)) {
        $tp = Get-TranslatedRelativePath $p $TemplateName $DownstreamName
        $reportLines.Add("| ``$p`` | ``$tp`` |")
    }
    $reportLines.Add("")
}

if ($baseAdded.Count -gt 0) {
    $reportLines.Add("## Added in Base Template ($($baseAdded.Count))")
    $reportLines.Add("| Base Template Path | Translated Downstream Path |")
    $reportLines.Add("| :--- | :--- |")
    foreach ($p in ($baseAdded | Sort-Object)) {
        $tp = Get-TranslatedRelativePath $p $TemplateName $DownstreamName
        $reportLines.Add("| ``$p`` | ``$tp`` |")
    }
    $reportLines.Add("")
}

if ($baseDeleted.Count -gt 0) {
    $reportLines.Add("## Deleted from Base Template ($($baseDeleted.Count))")
    $reportLines.Add("| Base Template Path | Translated Downstream Path |")
    $reportLines.Add("| :--- | :--- |")
    foreach ($p in ($baseDeleted | Sort-Object)) {
        $tp = Get-TranslatedRelativePath $p $TemplateName $DownstreamName
        $reportLines.Add("| ``$p`` | ``$tp`` |")
    }
    $reportLines.Add("")
}

$reportPath = Join-Path $syncStateDir "sync-report-$safeDownstreamKey-$fileStamp.md"
$latestReportPath = Join-Path $syncStateDir "latest-sync-report-$safeDownstreamKey.md"
$reportContent = ($reportLines -join "`r`n") + "`r`n"
Set-Content -Path $reportPath -Value $reportContent -Encoding UTF8
Set-Content -Path $latestReportPath -Value $reportContent -Encoding UTF8

Write-Host "  Base Delta vs Last Run ($previousRunAtUtc):" -ForegroundColor Cyan
Write-Host "    Added    : $($baseAdded.Count)" -ForegroundColor Green
Write-Host "    Modified : $($baseModified.Count)" -ForegroundColor Yellow
Write-Host "    Deleted  : $($baseDeleted.Count)" -ForegroundColor Red
Write-Host "  Delta Report : $latestReportPath" -ForegroundColor White

if (-not $DryRun -and -not $NoBaselineUpdate) {
    $baselineObj = [ordered]@{
        runAtUtc = $runTimestampUtc
        templateName = $TemplateName
        downstreamName = $DownstreamName
        files = $currentBaseHashes
    }
    $baselineObj | ConvertTo-Json -Depth 4 | Set-Content -Path $baselinePath -Encoding UTF8
    Write-Host "  Baseline Updated: $baselinePath" -ForegroundColor DarkGray
} else {
    Write-Host "  Baseline NOT updated (-DryRun or -NoBaselineUpdate specified)." -ForegroundColor DarkGray
}
Write-Host ""

Write-Host "==> Copying template files to staging workspace..." -ForegroundColor Cyan
$items = Get-ChildItem -Path $TemplateFolder -Force | Where-Object { $excludeFolders -notcontains $_.Name }
foreach ($item in $items) {
    Copy-Item -Path $item.FullName -Destination $stagingDir -Recurse -Force
}

# --- 8. Rename Staging Workspace to Match Downstream Project ---
if ($TemplateName -ne $DownstreamName) {
    Write-Host "==> Translating template brand '$TemplateName' -> '$DownstreamName' in staging..." -ForegroundColor Cyan
    $renameScript = Join-Path $stagingDir "scripts\Rename-Project.ps1"
    if (-not (Test-Path $renameScript)) {
        $renameScript = Join-Path $stagingDir "Rename-Project.ps1"
    }

    if (Test-Path $renameScript) {
        & pwsh -File $renameScript -TargetFolder $stagingDir -OldName $TemplateName -NewName $DownstreamName -Force
        if ($LASTEXITCODE -ne 0) {
            Write-Host "  ERROR: Staged mirror rename failed with exit code $LASTEXITCODE." -ForegroundColor Red
            exit $LASTEXITCODE
        }
        Write-Host "  Staged mirror successfully rebranded to '$DownstreamName'!" -ForegroundColor Green
    } else {
        Write-Host "  WARNING: Rename-Project.ps1 not found in staging. Performing direct text substitution..." -ForegroundColor Yellow
    }
} else {
    Write-Host "==> Template and Downstream project names match ('$TemplateName'). No rename needed in staging." -ForegroundColor DarkGray
}

Write-Host ""

# --- 9. Scan & Classify Files ---
Write-Host "=== File Classification & Safety Audit ===" -ForegroundColor Cyan

$stagedFiles = Get-ChildItem -Path (Join-Path $stagingDir "src") -Recurse -File -ErrorAction SilentlyContinue | Where-Object {
    $_.FullName -notmatch '[\\/](bin|obj|\.git|\.vs)[\\/]'
}

$newTemplateFiles = [System.Collections.Generic.List[string]]::new()
$updatedBaseFiles = [System.Collections.Generic.List[string]]::new()
$protectedModifiedFiles = [System.Collections.Generic.List[string]]::new()
$unchangedFiles = [System.Collections.Generic.List[string]]::new()

foreach ($sFile in $stagedFiles) {
    $relPath = $sFile.FullName.Substring($stagingDir.Length + 1)
    $downstreamFile = Join-Path $DownstreamFolder $relPath

    if (-not (Test-Path $downstreamFile)) {
        $newTemplateFiles.Add($relPath)
        continue
    }

    $stagedBytes = [System.IO.File]::ReadAllBytes($sFile.FullName)
    $downstreamBytes = [System.IO.File]::ReadAllBytes($downstreamFile)

    # Compute quick hash comparison
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $stagedHash = [System.BitConverter]::ToString($sha.ComputeHash($stagedBytes))
    $downstreamHash = [System.BitConverter]::ToString($sha.ComputeHash($downstreamBytes))

    if ($stagedHash -eq $downstreamHash) {
        $unchangedFiles.Add($relPath)
        # Align staged file timestamp with downstream file so Beyond Compare doesn't flag identical files as newer
        try {
            $sFile.LastWriteTimeUtc = (Get-Item -LiteralPath $downstreamFile).LastWriteTimeUtc
        } catch { }
        continue
    }

    # Content differs. Check if downstream file has [BaseModification]
    $downstreamText = [System.IO.File]::ReadAllText($downstreamFile)
    if ($downstreamText.IndexOf("[BaseModification", [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
        $protectedModifiedFiles.Add($relPath)
    } else {
        $updatedBaseFiles.Add($relPath)
    }
}

# --- 10. Execute Selected Mode ---
switch ($Mode) {
    { $_ -in @("Compare", "BeyondCompare") } {
        Write-Host "================================================================================" -ForegroundColor Cyan
        Write-Host "                       DIFF / COMPARISON PATHS READY                             " -ForegroundColor Yellow
        Write-Host "================================================================================" -ForegroundColor Cyan
        Write-Host ""
        Write-Host "  Source (Left  / Upstream Template):" -ForegroundColor Cyan
        Write-Host "    $stagingDir" -ForegroundColor White
        Write-Host ""
        Write-Host "  Target (Right / Downstream Project):" -ForegroundColor Cyan
        Write-Host "    $DownstreamFolder" -ForegroundColor White
        Write-Host ""
        Write-Host "  To compare in Beyond Compare via command line:" -ForegroundColor DarkGray
        Write-Host "    bcompare `"$stagingDir`" `"$DownstreamFolder`"" -ForegroundColor Green
        Write-Host "================================================================================" -ForegroundColor Cyan
        Write-Host ""

        if ($LaunchBeyondCompare) {
            if (-not $BeyondCompareExe) {
                $candidatePaths = @(
                    "C:\Program Files\Beyond Compare 5\BCompare.exe",
                    "C:\Program Files\Beyond Compare 4\BCompare.exe",
                    "$env:LOCALAPPDATA\Programs\Beyond Compare 5\BCompare.exe",
                    "$env:LOCALAPPDATA\Programs\Beyond Compare 4\BCompare.exe"
                )
                foreach ($cand in $candidatePaths) {
                    if (Test-Path $cand) {
                        $BeyondCompareExe = $cand
                        break
                    }
                }
                if (-not $BeyondCompareExe) {
                    $cmd = Get-Command BCompare.exe -ErrorAction SilentlyContinue
                    if ($cmd) { $BeyondCompareExe = $cmd.Source }
                }
            }

            if ($BeyondCompareExe -and (Test-Path $BeyondCompareExe)) {
                Write-Host "==> Launching Beyond Compare GUI..." -ForegroundColor Cyan
                $bcArgs = @(
                    $stagingDir,
                    $DownstreamFolder,
                    "/title1=Base Template ($TemplateName -> $DownstreamName)",
                    "/title2=Renamed Downstream ($DownstreamName)"
                )
                $proc = Start-Process -FilePath $BeyondCompareExe -ArgumentList $bcArgs -PassThru
                Write-Host "Beyond Compare started (Process ID: $($proc.Id))." -ForegroundColor Green
            } else {
                Write-Host "  WARNING: BCompare.exe was not found. Please open Beyond Compare manually using the paths above." -ForegroundColor Yellow
            }
        }

        if (-not $KeepStaging) {
            Write-Host "Staging files preserved at: $stagingDir" -ForegroundColor DarkGray
            Write-Host "Note: When you are finished comparing, you can remove .template-staging." -ForegroundColor DarkGray
        } else {
            Write-Host "Staging workspace preserved at: $stagingDir" -ForegroundColor Green
        }
    }

    "StageOnly" {
        Write-Host "==> StageOnly mode complete." -ForegroundColor Green
        Write-Host "  Renamed staging workspace is ready at:" -ForegroundColor Cyan
        Write-Host "  $stagingDir" -ForegroundColor White
        Write-Host ""
        Write-Host "You can compare this folder against your downstream project in any diff tool." -ForegroundColor DarkGray
    }

    "AutoApply" {
        if ($DryRun) {
            Write-Host "==> [DRY RUN] Would auto-apply $($newTemplateFiles.Count) new files and $($updatedBaseFiles.Count) updated base files." -ForegroundColor Magenta
            Write-Host "==> [DRY RUN] Would update TemplateGuard analyzers and locked manifest." -ForegroundColor Magenta
            Write-Host "==> [DRY RUN] Would preserve all *.Custom.cs files and $($protectedModifiedFiles.Count) [BaseModification] files." -ForegroundColor Magenta
        } else {
            Write-Host "==> Applying safe updates to downstream project..." -ForegroundColor Cyan

            # 1. Copy New Template Files
            foreach ($nf in $newTemplateFiles) {
                $src = Join-Path $stagingDir $nf
                $dest = Join-Path $DownstreamFolder $nf
                $destDir = [System.IO.Path]::GetDirectoryName($dest)
                if (-not (Test-Path $destDir)) { New-Item -ItemType Directory -Path $destDir -Force | Out-Null }
                Copy-Item -Path $src -Destination $dest -Force
                Write-Host "  [NEW] $nf" -ForegroundColor Green
            }

            # 2. Copy Safe Base Updates
            foreach ($uf in $updatedBaseFiles) {
                $src = Join-Path $stagingDir $uf
                $dest = Join-Path $DownstreamFolder $uf
                Copy-Item -Path $src -Destination $dest -Force
                Write-Host "  [UPDATED] $uf" -ForegroundColor Cyan
            }

            # 3. Synchronize TemplateGuard NuGet Package (remove loose .basefiles.json & TemplateGuard.Analyzers.dll)
            foreach ($looseName in @(".basefiles.json", "TemplateGuard.Analyzers.dll")) {
                $looseDest = Join-Path $DownstreamFolder "tools\TemplateGuard\$looseName"
                if (Test-Path $looseDest) {
                    Set-ItemProperty -Path $looseDest -Name IsReadOnly -Value $false -ErrorAction SilentlyContinue
                    Remove-Item -Path $looseDest -Force
                }
            }

            # Purge any stale or misnamed downstream nupkg packages before copying clean upstream packages
            Get-ChildItem -Path (Join-Path $DownstreamFolder "tools\TemplateGuard") -Filter "*.nupkg" -File -ErrorAction SilentlyContinue |
                Where-Object { $_.Name -ne "BlazorEnterprise.TemplateGuard.1.0.0.nupkg" } |
                Remove-Item -Force -ErrorAction SilentlyContinue

            $stagedPackages = Get-ChildItem -Path (Join-Path $stagingDir "tools\TemplateGuard") -Filter "*.nupkg" -File -ErrorAction SilentlyContinue
            foreach ($pkg in $stagedPackages) {
                $destPkg = Join-Path $DownstreamFolder "tools\TemplateGuard\$($pkg.Name)"
                Copy-Item -Path $pkg.FullName -Destination $destPkg -Force
                Write-Host "  [GOVERNANCE] Updated tools/TemplateGuard/$($pkg.Name)" -ForegroundColor Green
            }

            # Ensure TemplateGuard.Tool / generate-base-manifest.ps1 are stripped from downstream Directory.Build.targets
            $downstreamTargetsPath = Join-Path $DownstreamFolder "Directory.Build.targets"
            if (Test-Path $downstreamTargetsPath) {
                $targetsContent = Get-Content -Path $downstreamTargetsPath -Raw -Encoding utf8
                if ($targetsContent -match 'TemplateGuard\.Tool|generate-base-manifest\.ps1') {
                    $newTargets = $targetsContent -replace '(?m)^\s*<!-- 1\. Base Manifest Scan[^\r\n]*-->\r?\n', ''
                    $newTargets = $newTargets -replace '(?s)\s*<Exec\s+Command="[^"]*TemplateGuard\.Tool[^"]*"[^>]*/>\s*', "`r`n"
                    $newTargets = $newTargets -replace '(?m)^\s*<Exec\s+Command="[^"]*generate-base-manifest\.ps1[^"]*"[^>]*/>\r?\n', ''
                    Set-Content -Path $downstreamTargetsPath -Value $newTargets -NoNewline -Encoding utf8
                    Write-Host "  [GOVERNANCE] Stripped TemplateGuard.Tool & generate-base-manifest.ps1 from Directory.Build.targets" -ForegroundColor Green
                }
            }

            Write-Host ""
            Write-Host "==> AutoApply synchronization completed successfully!" -ForegroundColor Green

            if ($protectedModifiedFiles.Count -gt 0) {
                Write-Host "  REMINDER: Review the $($protectedModifiedFiles.Count) [BaseModification] file(s) in Beyond Compare." -ForegroundColor Yellow
            }
        }

        if (-not $KeepStaging -and -not $DryRun) {
            Remove-Item -Path $stagingDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

# --- 11. Final Base-Template Change Summary (Added / Deleted / Changed) ---
Write-Host ""
Write-Host "================================================================================" -ForegroundColor Cyan
Write-Host "  BASE TEMPLATE CHANGE SUMMARY (vs. $previousRunAtUtc)" -ForegroundColor Cyan
Write-Host "================================================================================" -ForegroundColor Cyan
Write-Host "  Added   : $($baseAdded.Count)" -ForegroundColor Green
Write-Host "  Deleted : $($baseDeleted.Count)" -ForegroundColor Red
Write-Host "  Changed : $($baseModified.Count)" -ForegroundColor Yellow
Write-Host "  Report  : $latestReportPath" -ForegroundColor DarkGray
Write-Host ""

Write-Host "=== ADDED ($($baseAdded.Count)) ===" -ForegroundColor Green
if ($baseAdded.Count -eq 0) {
    Write-Host "  (none)" -ForegroundColor DarkGray
} else {
    foreach ($p in ($baseAdded | Sort-Object)) {
        Write-Host "  $(Join-Path $TemplateFolder $p)" -ForegroundColor Green
    }
}
Write-Host ""

Write-Host "=== DELETED ($($baseDeleted.Count)) ===" -ForegroundColor Red
if ($baseDeleted.Count -eq 0) {
    Write-Host "  (none)" -ForegroundColor DarkGray
} else {
    foreach ($p in ($baseDeleted | Sort-Object)) {
        Write-Host "  $(Join-Path $TemplateFolder $p)" -ForegroundColor Red
    }
}
Write-Host ""

Write-Host "=== CHANGED ($($baseModified.Count)) ===" -ForegroundColor Yellow
if ($baseModified.Count -eq 0) {
    Write-Host "  (none)" -ForegroundColor DarkGray
} else {
    foreach ($p in ($baseModified | Sort-Object)) {
        Write-Host "  $(Join-Path $TemplateFolder $p)" -ForegroundColor Yellow
    }
}
Write-Host ""
