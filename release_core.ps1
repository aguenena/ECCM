# ECCM release engine - called by the generated release_vXYZ.ps1 (make one with new_release.bat <version>), not on its own.
# Steps: 0 checks + BEFORE SQL  1 build  2 commit + tag  3 push  4 deploy to Azure (release.ps1)  5 guides  6 release log
# Needs: dotnet, git, az CLI (az login). Optional: PowerShell module SqlServer (Install-Module SqlServer -Scope CurrentUser)
# for -RunSql and the automatic release-log update; without it the script writes the SQL to run in SSMS.
param(
    [Parameter(Mandatory)][string]$Version,
    [string]$Title = "",
    [string]$CommitBody = "",
    [string[]]$BeforeSql = @(),
    [string]$NotesSql = "",
    [switch]$SkipRelease, [switch]$SkipPush, [switch]$SkipGuides, [switch]$SkipCut, [switch]$Yes, [switch]$RunSql
)
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
$sqlServer = "amspecopsapps.database.windows.net"; $database = "AmSpecApps"
$sqlDir = Join-Path $PSScriptRoot "..\sql\app"
$label = if ($Title) { "ECCM $Version`: $Title" } else { "ECCM $Version" }

function Invoke-EccmSql([string]$File, [string]$Query) {
    # runs a script / query on AmSpecApps with the az login account; $false when the SqlServer module is missing
    if (-not (Get-Module -ListAvailable -Name SqlServer)) { return $false }
    Import-Module SqlServer -ErrorAction Stop
    $token = (az account get-access-token --resource https://database.windows.net/ --query accessToken -o tsv)
    if ($LASTEXITCODE -ne 0 -or -not $token) { throw "az account get-access-token failed (az login first)." }
    $common = @{ ServerInstance = $sqlServer; Database = $database; AccessToken = $token; QueryTimeout = 900; ErrorAction = "Stop" }
    if ($File) { Invoke-Sqlcmd @common -InputFile $File -Verbose 4>&1 | ForEach-Object { Write-Host "    $_" } }
    else       { Invoke-Sqlcmd @common -Query $Query | Out-Null }
    return $true
}

# ---- 0. checks -------------------------------------------------------------------------------------
Write-Host "== $label" -ForegroundColor Cyan
# GitHub (aguenena/ECCM) gets only the web app: ASP must be its own repository (one time: make_asp_repo.bat)
if (-not (Test-Path (Join-Path $PSScriptRoot ".git"))) { throw "ASP is not its own git repository yet: run make_asp_repo.bat once (nothing done)." }
$rootDir = Split-Path $PSScriptRoot -Parent
$proj = [xml](Get-Content "Eccm.Web\Eccm.Web.csproj")
$csVersion = ($proj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if ($csVersion -ne $Version) { throw "Eccm.Web.csproj says version $csVersion, this script releases $Version. Run new_release.bat again." }

$scripts = @($BeforeSql) + @(if ($NotesSql) { $NotesSql }) | Where-Object { $_ } | Select-Object -Unique
foreach ($s in $scripts) {
    $p = Join-Path $sqlDir $s
    if (-not (Test-Path $p)) { throw "SQL script not found: sql\app\$s" }
}
if ($NotesSql -and (Select-String -Path (Join-Path $sqlDir $NotesSql) -Pattern "TODO" -SimpleMatch -Quiet)) {
    throw "sql\app\$NotesSql still has TODO lines: write the release notes first (nothing done)."
}
if ($scripts.Count -gt 0 -and -not $SkipRelease) {
    Write-Host "BEFORE the release, on $database ($sqlServer):"; $scripts | ForEach-Object { Write-Host "  sql\app\$_" }
    if ($RunSql) {
        foreach ($s in $scripts) {
            Write-Host "  running $s ..." -ForegroundColor DarkGray
            if (-not (Invoke-EccmSql -File (Join-Path $sqlDir $s))) { throw "-RunSql needs the PowerShell module SqlServer (Install-Module SqlServer -Scope CurrentUser), or run the scripts in SSMS and release without -RunSql." }
        }
    } elseif (-not $Yes) {
        $a = Read-Host "Have these been run on $database? (y/n)"
        if ($a -notmatch '^[yY]') { throw "Run them first (SSMS, or release again with -RunSql). Nothing done." }
    }
}

# ---- 1. build --------------------------------------------------------------------------------------
Write-Host "1/6 Build (Release) ..." -ForegroundColor Cyan
Get-Process -Name "Eccm.Web" -ErrorAction SilentlyContinue | Stop-Process -Force     # a running local app locks the DLLs
Start-Sleep -Seconds 1
$ErrorActionPreference = "Continue"   # dotnet writes to stderr: exit code is checked instead
dotnet build Eccm.sln -c Release -nologo 2>&1 | Out-File -Encoding utf8 build_log.txt
$buildExit = $LASTEXITCODE
$ErrorActionPreference = "Stop"
if ($buildExit -ne 0) { Select-String -Path build_log.txt -Pattern ": error " | Select-Object -First 20 | ForEach-Object { $_.Line }; throw "Build failed: see ASP\build_log.txt (nothing committed or released)." }
Select-String -Path build_log.txt -Pattern "Warn|Error\(s\)" | Select-Object -Last 2 | ForEach-Object { "  " + $_.Line.Trim() }

# ---- 2. commit + tag -------------------------------------------------------------------------------
Write-Host "2/6 Commit and tag v$Version ..." -ForegroundColor Cyan
$retag = $false
git add -A
if (git status --porcelain) {
    $tagExists = [bool](git tag --list "v$Version")
    $subject = if ($tagExists) { "$label (fix)" } else { $label }
    if ($CommitBody) { git commit -m $subject -m $CommitBody } else { git commit -m $subject }
    if ($LASTEXITCODE -ne 0) { throw "git commit failed." }
    if ($tagExists) { git tag -f -a "v$Version" -m $label; $retag = $true }
} else { Write-Host "  nothing to commit" }
if (-not (git tag --list "v$Version")) { git tag -a "v$Version" -m $label }
$commit = (git rev-parse --short HEAD).Trim()
# sql, migration, documentation: LOCAL commit + tag in the ECCM repository (never pushed), so each version's SQL is kept
if (Test-Path (Join-Path $rootDir ".git")) {
    $ErrorActionPreference = "Continue"
    git -C $rootDir add -A
    if (git -C $rootDir status --porcelain) { git -C $rootDir commit -q -m "$label (sql, migration, documentation)" -m "Web app: ASP commit $commit" }
    if (-not (git -C $rootDir tag --list "v$Version")) { git -C $rootDir tag -a "v$Version" -m $label }
    $ErrorActionPreference = "Stop"
    Write-Host "  ECCM (local, not pushed): sql / documentation committed and tagged v$Version"
}

# ---- 3. push ---------------------------------------------------------------------------------------
Write-Host "3/6 Push the web app (ASP) to GitHub ..." -ForegroundColor Cyan
$remotes = @(git remote)
if ($SkipPush) { Write-Host "  skipped (-SkipPush)" }
elseif ($remotes.Count -eq 0) { Write-Host "  no git remote yet - skipped. Add one once: git remote add origin https://github.com/aguenena/ECCM.git" -ForegroundColor Yellow }
else {
    # a release moves main to the released commit (fast-forward only): main on GitHub = what runs in eccm-web
    $branch = (git rev-parse --abbrev-ref HEAD).Trim()
    $moveMain = $false
    if ($branch -ne "main") {
        $ErrorActionPreference = "Continue"
        git merge-base --is-ancestor main HEAD 2>$null
        $moveMain = ($LASTEXITCODE -eq 0)
        $ErrorActionPreference = "Stop"
        if ($moveMain) { git branch -f main HEAD | Out-Null; Write-Host "  local main moved to $commit (fast-forward from $branch)" }
        else { Write-Host "  main is not an ancestor of ${branch}: main left as is (merge $branch into main yourself)." -ForegroundColor Yellow }
    }
    foreach ($r in $remotes) {
        git push -u $r HEAD
        if ($LASTEXITCODE -ne 0) {
            throw ("git push $r failed. Signed in to GitHub (Git Credential Manager opens a browser)? If the GitHub repository was created " +
                   "with its own README / licence commit, run once: git pull $r main --allow-unrelated-histories, then release again.")
        }
        if ($branch -ne "main" -and $moveMain) {
            git push $r main
            if ($LASTEXITCODE -ne 0) { throw "git push $r main failed (same fix as above)." }
        }
        if ($retag) { git push -f $r "v$Version" } else { git push $r "v$Version" }
    }
}

# ---- 4. deploy -------------------------------------------------------------------------------------
if ($SkipRelease) { Write-Host "Done: built, committed, tagged v$Version ($commit); Azure release skipped." -ForegroundColor Green; return }
Write-Host "4/6 Deploy to Azure (container app eccm-web) ..." -ForegroundColor Cyan
& "$PSScriptRoot\release.ps1" -Notes $label
if ($LASTEXITCODE -ne 0 -and $null -ne $LASTEXITCODE) { throw "release.ps1 failed." }

# ---- 5. guides -------------------------------------------------------------------------------------
if (-not $SkipGuides) {
    Write-Host "5/6 Upload the Help guides ..." -ForegroundColor Cyan
    try { & "$PSScriptRoot\upload_guides.ps1" }
    catch { Write-Host "  guide upload failed: $($_.Exception.Message) - the Help links say 'not available yet' until upload_guides.ps1 runs." -ForegroundColor Yellow }
}

# ---- 6. release log: "Unreleased" becomes this version ---------------------------------------------
if (-not $SkipCut) {
    Write-Host "6/6 Release log (eccm.adm_app_release) ..." -ForegroundColor Cyan
    $cut = @"
SET XACT_ABORT ON;
BEGIN TRAN;
IF EXISTS (SELECT 1 FROM eccm.adm_app_release WHERE version = N'$Version')
    UPDATE eccm.adm_app_release SET status = N'Released', released_on = SYSUTCDATETIME(), git_tag = N'v$Version', git_commit = N'$commit'
    WHERE version = N'$Version';
ELSE
    UPDATE eccm.adm_app_release SET version = N'$Version', status = N'Released', released_on = SYSUTCDATETIME(),
           git_tag = N'v$Version', git_commit = N'$commit', notes = COALESCE(NULLIF(N'$($Title -replace "'", "''")', N''), notes)
    WHERE version = N'Unreleased';
IF NOT EXISTS (SELECT 1 FROM eccm.adm_app_release WHERE version = N'Unreleased')
    INSERT eccm.adm_app_release (version, status, notes) VALUES (N'Unreleased', N'Open', N'Changes since $Version, not yet released.');
COMMIT;
"@
    $done = $false
    try { $done = Invoke-EccmSql -Query $cut } catch { Write-Host "  $($_.Exception.Message)" -ForegroundColor Yellow }
    if ($done) { Write-Host "  v$Version marked Released (commit $commit)" }
    else {
        $dir = Join-Path $PSScriptRoot "..\_archive\releases"; New-Item -ItemType Directory -Force -Path $dir | Out-Null
        $f = Join-Path $dir "cut_v$Version.sql"; Set-Content -Path $f -Value $cut -Encoding utf8
        Write-Host "  Run in SSMS on $database to mark v$Version released: _archive\releases\cut_v$Version.sql" -ForegroundColor Yellow
    }
}
Write-Host ""
Write-Host "Released $label ($commit). Check the side rail footer and Admin > Release log." -ForegroundColor Green
