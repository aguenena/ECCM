# ECCM 0.3.0 (Manager access & admin tiers): build, commit, tag, push, deploy (container app eccm-web), guides, release log.
# Written 2026-12-01 in the new_release.ps1 format; edit the values below freely.
#   .\release_v030.ps1                 everything
#   .\release_v030.ps1 -SkipRelease    build + commit + tag + push only
#   -RunSql      run the BEFORE scripts on AmSpecApps from here (PowerShell module SqlServer + az login); otherwise run them in SSMS
#   -Yes         skip the "SQL run?" question      -SkipPush  -SkipGuides  -SkipCut (leave the release log as it is)
# BEFORE (on AmSpecApps, in this order): sql\app\12_eccm_nam_manager_rights.sql (already run 2026-12-01, re-runnable: adds nothing twice),
#   then sql\app\13_eccm_release_0.3.0_notes.sql (release notes)
# Config: appsettings.json Eccm:SystemAdminGroupId = ECCM_System_Admins (cd65670b-b5ef-49d6-8f65-d77b0d6a2442); Eccm:SystemAdmins = UPN fallback
# Needs: dotnet, git, az CLI (az login). One-time Azure setup: ..\documentation\web app\azure_setup.bat
param([switch]$SkipRelease, [switch]$SkipPush, [switch]$SkipGuides, [switch]$SkipCut, [switch]$Yes, [switch]$RunSql)
$release = @{
    Version    = '0.3.0'
    Title      = 'Manager access & admin tiers'
    CommitBody = 'Security: System Admin role (Entra ECCM_System_Admins) with the platform pages (sign-in log, release log, sync, how it''s built); Admin side rail by role; audit log for admins only; manager grants limited to Steward / Viewer at their offices for rolled-out types; catalog for admins and Region-or-wider stewards (own types only, never wider than their grant); privacy rules for admins and Privacy officers; credential type pages for people with a team or grant where the type is rolled out. Features: Users & scope for team, area, regional and branch managers; office list follows the manager; documents list follows the rollout phases; filters on Grants and Managers; manager job title, location, region, country. SQL: 12 (NAM manager location grants), 13 (release notes).'
    BeforeSql  = @('12_eccm_nam_manager_rights.sql')
    NotesSql   = '13_eccm_release_0.3.0_notes.sql'
}
& "$PSScriptRoot\release_core.ps1" @release -SkipRelease:$SkipRelease -SkipPush:$SkipPush -SkipGuides:$SkipGuides -SkipCut:$SkipCut -Yes:$Yes -RunSql:$RunSql
