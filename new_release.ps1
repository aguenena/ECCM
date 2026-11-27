# Makes the release script for a new ECCM version, like W&M's release_v204.ps1:
#   new_release.bat                 next patch version (0.2.0 -> 0.2.1), or the csproj version if it has no git tag yet
#   new_release.bat 0.3.0           that version            new_release.bat -Bump minor   0.2.x -> 0.3.0
#   new_release.bat 0.2.1 -Title "fix verification queue count"
#   -NoNotes   no release-notes SQL (notes already in another script)      -Force   overwrite an existing release_vXYZ.ps1
# It: 1 sets <Version> in Eccm.Web\Eccm.Web.csproj (the app shows it)
#     2 lists the sql\app scripts added or changed since the last tag (BEFORE scripts, run on AmSpecApps before the release)
#     3 writes sql\app\NN_eccm_release_<version>_notes.sql: release notes for Admin > Release log, pre-filled from the commits
#       since the last tag, with TODO lines to finish (the release refuses to start while TODO is left)
#     4 writes release_vXYZ.ps1 + release_vXYZ.bat (build, commit, tag, push, deploy to eccm-web, guides, release log)
param(
    [Parameter(Position = 0)][string]$Version = "",
    [ValidateSet("patch", "minor", "major")][string]$Bump = "patch",
    [string]$Title = "",
    [switch]$NoNotes,
    [switch]$Force
)
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
$csproj = "Eccm.Web\Eccm.Web.csproj"
$sqlDir = Join-Path $PSScriptRoot "..\sql\app"

# ---- version ---------------------------------------------------------------------------------------
$xml = [xml](Get-Content $csproj)
$current = ($xml.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $Version) {
    if (git tag --list "v$current") {
        $p = $current.Split('.') | ForEach-Object { [int]$_ }
        switch ($Bump) { "major" { $p = @($p[0] + 1, 0, 0) } "minor" { $p = @($p[0], $p[1] + 1, 0) } default { $p = @($p[0], $p[1], $p[2] + 1) } }
        $Version = $p -join '.'
    } else { $Version = $current }
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 0.2.1 (got '$Version')." }
if (git tag --list "v$Version") { throw "v$Version is already tagged (released). Pick a higher version." }
$code = $Version -replace '\.', ''
$ps1 = "release_v$code.ps1"; $bat = "release_v$code.bat"
if ((Test-Path $ps1) -and -not $Force) { throw "$ps1 exists. Edit it, or run again with -Force to regenerate." }

if ($current -ne $Version) {
    $text = Get-Content $csproj -Raw
    $text = $text -replace "<Version>[^<]*</Version>", "<Version>$Version</Version>"
    Set-Content -Path $csproj -Value $text -NoNewline -Encoding utf8
    Write-Host "Eccm.Web.csproj: $current -> $Version"
}

# ---- what changed since the last release -----------------------------------------------------------
$ErrorActionPreference = "Continue"          # Windows PowerShell: git's "no names found" on stderr must not stop the script
$lastTag = (git describe --tags --abbrev=0 --match "v*" 2>$null)
if ($LASTEXITCODE -ne 0 -or -not $lastTag) { $lastTag = $null }
$ErrorActionPreference = "Stop"
# SQL lives in the local ECCM repository (..), tagged by every release with the same vX.Y.Z; the web app in ASP\.git
$rootDir = Split-Path $PSScriptRoot -Parent
$ErrorActionPreference = "Continue"
$rootTag = (git -C $rootDir describe --tags --abbrev=0 --match "v*" 2>$null)
if ($LASTEXITCODE -ne 0 -or -not $rootTag) { $rootTag = $null }
$ErrorActionPreference = "Stop"
$changedSql = @()
if ($rootTag) { $changedSql += git -C $rootDir diff --name-only $rootTag -- sql/app }
$changedSql += git -C $rootDir status --porcelain -- sql/app | ForEach-Object { $_.Substring(3).Trim('"') }
$before = $changedSql | Where-Object { $_ -match '\.sql$' -and $_ -notmatch '_release_[\d\.]+_notes\.sql$' } |
          ForEach-Object { Split-Path $_ -Leaf } | Sort-Object -Unique
$commits = if ($lastTag) { @(git log "$lastTag..HEAD" --pretty=format:%s) } else { @() }
$changedFiles = if ($lastTag) { @(git diff --name-only $lastTag) } else { @() }
$changedFiles += git status --porcelain | ForEach-Object { $_.Substring(3).Trim('"') }
$changedFiles += $changedSql
$changedFiles = $changedFiles | Where-Object { $_ } | Sort-Object -Unique

# ---- release notes SQL -----------------------------------------------------------------------------
$notesFile = ""
if (-not $NoNotes) {
    $existing = Get-ChildItem $sqlDir -Filter "*_eccm_release_$($Version)_notes.sql" | Select-Object -First 1
    if ($existing) { $notesFile = $existing.Name; Write-Host "Release notes already there: sql\app\$notesFile" }
    else {
        $nums = Get-ChildItem $sqlDir -Filter "*.sql" | ForEach-Object { if ($_.Name -match '^(\d+)_') { [int]$Matches[1] } }
        $nn = "{0:D2}" -f ((($nums | Measure-Object -Maximum).Maximum) + 1)
        $notesFile = "$($nn)_eccm_release_$($Version)_notes.sql"
        $q = { param($s) ($s -replace "'", "''") }
        $now = Get-Date -Format "yyyy-MM-dd HH:mm"
        $rows = @()
        $i = 0
        foreach ($c in $commits) {
            $i++
            $rows += "(N'$((Get-Date).AddMinutes($i).ToString('yyyy-MM-dd HH:mm'))', N'Change', N'TODO area', N'$(& $q $c)', N'TODO details', NULL, NULL)"
        }
        if ($rows.Count -eq 0) { $rows += "(N'$now', N'New feature', N'TODO area', N'TODO title', N'TODO details', NULL, NULL)" }
        $fileList = ($changedFiles | ForEach-Object { "     $_" }) -join "`r`n"
        $sql = @"
/* Run in: AmSpecApps (amspecopsapps), before release_v$code.bat. Safe to re-run.
   ECCM $Version - release notes for Admin > Release log (eccm.adm_app_release / adm_release_change, sql\app\11).
   Recorded under "Unreleased"; release_v$code.bat marks it v$Version (released, tag, commit) after the deploy.
   Generated by new_release.ps1 on $now. Fill every TODO (the release will not start while one is left).
     change_type: New feature | Change | Fix | Security | Data      area: Admin, Access, Catalog, Credentials, Help, Menu, Self-service ...
     db_script: number of the sql\app script it needs (e.g. N'12') or NULL      source_ref: main files changed, or NULL
   Changed since $(if ($lastTag) { $lastTag } else { 'the last commit (no tag yet)' }):
$fileList
*/
IF DB_NAME() <> N'AmSpecApps' BEGIN RAISERROR('Connect to AmSpecApps and run again. Nothing was changed.', 16, 1); SET NOEXEC ON; END;
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRAN;
IF NOT EXISTS (SELECT 1 FROM eccm.adm_app_release WHERE version = N'Unreleased')
    INSERT eccm.adm_app_release (version, status, notes) VALUES (N'Unreleased', N'Open', N'Changes for $Version, not yet released.');
DECLARE @rel int = (SELECT release_id FROM eccm.adm_app_release WHERE version = N'Unreleased');
DECLARE @c TABLE (changed_on datetime2(0), change_type nvarchar(20), area nvarchar(60), title nvarchar(200), details nvarchar(2000), db_script nvarchar(40), source_ref nvarchar(300));
INSERT @c VALUES
$($rows -join ",`r`n");

INSERT eccm.adm_release_change (release_id, changed_on, change_type, area, title, details, db_script, source_ref)
SELECT @rel, c.changed_on, c.change_type, c.area, c.title, c.details, c.db_script, c.source_ref
FROM @c c
WHERE NOT EXISTS (SELECT 1 FROM eccm.adm_release_change x WHERE x.release_id = @rel AND x.title = c.title);
COMMIT;
PRINT 'ECCM $Version release notes recorded under Unreleased';
GO
SET NOEXEC OFF;
GO
"@
        Set-Content -Path (Join-Path $sqlDir $notesFile) -Value $sql -Encoding utf8
        Write-Host "Written: sql\app\$notesFile  (fill the TODO lines)"
    }
}

# ---- release_vXYZ.ps1 / .bat -----------------------------------------------------------------------
function Lit([string]$s) { "'" + ($s -replace "'", "''") + "'" }
$beforeLit = if ($before) { ($before | ForEach-Object { Lit $_ }) -join ", " } else { "" }
$beforeText = if ($before) { ($before | ForEach-Object { "sql\app\$_" }) -join ", " } else { "none" }
$titleText = if ($Title) { " ($Title)" } else { "" }
$script = @"
# ECCM $Version$($titleText): build, commit, tag, push, deploy (container app eccm-web), guides, release log.
# Generated by new_release.ps1 on $(Get-Date -Format 'yyyy-MM-dd HH:mm'); edit the values below freely.
#   .\release_v$code.ps1                 everything
#   .\release_v$code.ps1 -SkipRelease    build + commit + tag + push only
#   -RunSql      run the BEFORE scripts on AmSpecApps from here (PowerShell module SqlServer + az login); otherwise run them in SSMS
#   -Yes         skip the "SQL run?" question      -SkipPush  -SkipGuides  -SkipCut (leave the release log as it is)
# BEFORE (on AmSpecApps, in this order): $beforeText$(if ($notesFile) { ", then sql\app\$notesFile (release notes)" })
# Needs: dotnet, git, az CLI (az login). One-time Azure setup: ..\documentation\web app\azure_setup.bat
param([switch]`$SkipRelease, [switch]`$SkipPush, [switch]`$SkipGuides, [switch]`$SkipCut, [switch]`$Yes, [switch]`$RunSql)
`$release = @{
    Version    = $(Lit $Version)
    Title      = $(Lit $Title)
    CommitBody = $(Lit $(if ($commits) { "Since $($lastTag): " + ($commits -join '; ') } else { "" }))
    BeforeSql  = @($beforeLit)
    NotesSql   = $(Lit $notesFile)
}
& "`$PSScriptRoot\release_core.ps1" @release -SkipRelease:`$SkipRelease -SkipPush:`$SkipPush -SkipGuides:`$SkipGuides -SkipCut:`$SkipCut -Yes:`$Yes -RunSql:`$RunSql
"@
Set-Content -Path $ps1 -Value $script -Encoding utf8
$batText = @"
@echo off
rem ECCM $Version$($titleText): build, commit, tag, push and deploy to Azure in one go (see $ps1). az login first.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0$ps1" %*
pause
"@
Set-Content -Path $bat -Value $batText -Encoding ascii
Write-Host "Written: $ps1, $bat"
Write-Host ""
Write-Host "Next:" -ForegroundColor Green
$n = 1
if ($notesFile) { Write-Host "  $n. Fill the TODO lines in sql\app\$notesFile"; $n++ }
Write-Host "  $n. Run on AmSpecApps: $beforeText$(if ($notesFile) { ", $notesFile" })   (or add -RunSql to the release)"; $n++
Write-Host "  $n. $bat"
