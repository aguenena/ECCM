# ONE TIME: makes ASP its own git repository (like W&M), so GitHub (https://github.com/aguenena/ECCM) only gets the web app.
#   ASP\.git      new repository, branch main, starting fresh (the earlier history stays in the local ECCM repository), remote origin = GitHub
#   ECCM\.git     stays LOCAL ONLY (sql, migration, documentation): stops tracking ASP (files are NOT deleted), origin removed
# Step 4 commits the current ASP files (your latest edits included) as the first commit of the new repository.
# GitHub: if the repository already holds the whole ECCM folder (0.2.0 was first pushed from ECCM\.git), step 5 REPLACES it after
# you type YES: main is force-pushed with the ASP-only history, other branches and the old v0.2.0 tag are deleted on GitHub
# (release_v020.bat pushes the tag again on the web-app commit). Answer anything else to leave GitHub as it is.
# Run from anywhere: ASP\make_asp_repo.bat. Needs git and GitHub sign-in.
$ErrorActionPreference = "Stop"
$asp = $PSScriptRoot
$root = Split-Path $asp -Parent
$url = "https://github.com/aguenena/ECCM.git"
if (Test-Path (Join-Path $asp ".git")) { throw "ASP\.git already exists: nothing to do." }
if (-not (Test-Path (Join-Path $root ".git"))) { throw "No git repository in $root." }

function Invoke-Git {
    # no named parameter on purpose: git switches such as -D / -b must reach git, not bind to a PowerShell parameter
    $dir = $args[0]; $a = @($args | Select-Object -Skip 1)
    $ErrorActionPreference = "Continue"
    & git.exe -C $dir @a
    $code = $LASTEXITCODE
    $ErrorActionPreference = "Stop"
    if ($code -ne 0) { throw "git -C $dir $($a -join ' ') failed (exit $code)." }
}

Write-Host "1/6 Check ..." -ForegroundColor Cyan
Write-Host "  ECCM repository: $root (keeps the full history, local only)"

Write-Host "2/6 New repository in ASP (branch main) ..." -ForegroundColor Cyan
Invoke-Git $asp init -b main
Copy-Item (Join-Path $root ".gitattributes") (Join-Path $asp ".gitattributes") -ErrorAction SilentlyContinue
@"
# ECCM web app (ASP) - pushed to https://github.com/aguenena/ECCM. NEVER commit employee data (PII) or secrets.
**/bin/
**/obj/
.vs/
*.user
*.suo
build_log.txt
**/appsettings.*.local.json
**/appsettings.Production.json
**/secrets.json
.env
*.pfx
*.pem
*.key
*.pdf
*.csv
*.xlsx
"@ | Set-Content -Path (Join-Path $asp ".gitignore") -Encoding ascii
Invoke-Git $asp config user.name  ((git -C $root config user.name))
Invoke-Git $asp config user.email ((git -C $root config user.email))
Invoke-Git $asp remote add origin $url

Write-Host "3/6 ECCM repository: stop tracking ASP (files stay), local only ..." -ForegroundColor Cyan
Invoke-Git $root rm -r --cached --quiet ASP
Add-Content -Path (Join-Path $root ".gitignore") -Value "`r`n# --- ASP is its own repository (ASP\.git -> $url) ---`r`nASP/"
Invoke-Git $root add .gitignore
Invoke-Git $root commit -m "ASP moved to its own repository (ASP\.git, pushed to $url); this repository stays local (sql, migration, documentation)"
if ((git -C $root remote) -contains "origin") { Invoke-Git $root remote remove origin }

Write-Host "4/6 First commit of the web app ..." -ForegroundColor Cyan
Invoke-Git $asp add -A
Invoke-Git $asp commit -q -m "ECCM web app (ASP) - own repository; earlier history in the local ECCM repository"

Write-Host "5/6 GitHub: only the web app ..." -ForegroundColor Cyan
$ErrorActionPreference = "Continue"
$remoteHeads = @(git -C $asp ls-remote --heads origin 2>$null | ForEach-Object { ($_ -split "\s+")[1] -replace '^refs/heads/', '' })
$remoteTags  = @(git -C $asp ls-remote --tags origin 2>$null | ForEach-Object { ($_ -split "\s+")[1] -replace '^refs/tags/', '' -replace '\^\{\}$', '' } | Sort-Object -Unique)
$ErrorActionPreference = "Stop"
if ($remoteHeads.Count -eq 0) { Write-Host "  GitHub repository is empty: release_v020.bat pushes main and the tag." }
else {
    Write-Host "  GitHub has branch(es): $($remoteHeads -join ', ')$(if ($remoteTags) { '; tag(s): ' + ($remoteTags -join ', ') })"
    Write-Host "  They hold the whole ECCM folder (0.2.0 first push). Replace with the web app only: force-push main (ASP history), delete the other"
    Write-Host "  branches and the tags on GitHub? The old commits disappear from GitHub (your local ECCM repository keeps them)."
    $a = Read-Host "  Type YES to replace GitHub"
    if ($a -ceq "YES") {
        Invoke-Git $asp push -f -u origin main
        foreach ($b in $remoteHeads | Where-Object { $_ -ne "main" }) { Invoke-Git $asp push origin --delete $b }
        foreach ($t in $remoteTags) { Invoke-Git $asp push origin ":refs/tags/$t" }
        Write-Host "  GitHub now holds only the web app (main). release_v020.bat adds the tag v0.2.0 again." -ForegroundColor Green
    } else { Write-Host "  GitHub left as is: the next release push will be refused until it is replaced (run: git -C ASP push -f origin main)." -ForegroundColor Yellow }
}

Write-Host "6/6 Done." -ForegroundColor Green
Write-Host "  ASP\.git : branch main, remote origin = $url"
Write-Host "  ECCM\.git: local only, ASP ignored"
Write-Host "  Next: release_v020.bat"
