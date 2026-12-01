# ECCM 0.3.1 (Manager grants: rolled-out types only): build, commit, tag, push, deploy (container app eccm-web), guides, release log.
# Written 2026-12-01 in the new_release.ps1 format; edit the values below freely.
#   .\release_v031.ps1                 everything
#   .\release_v031.ps1 -SkipRelease    build + commit + tag + push only
#   -RunSql      run the BEFORE scripts on AmSpecApps from here (PowerShell module SqlServer + az login); otherwise run them in SSMS
#   -Yes         skip the "SQL run?" question      -SkipPush  -SkipGuides  -SkipCut (leave the release log as it is)
# BEFORE (on AmSpecApps): sql\app\14_eccm_release_0.3.1_notes.sql (release notes only, no schema change)
# Needs: dotnet, git, az CLI (az login).
param([switch]$SkipRelease, [switch]$SkipPush, [switch]$SkipGuides, [switch]$SkipCut, [switch]$Yes, [switch]$RunSql)
$release = @{
    Version    = '0.3.1'
    Title      = 'Manager grants: rolled-out types only'
    CommitBody = 'Users & scope, managers (non-admins): no "All types" grant (ECCM admins only); credential types offered only when active, in a live roll-out phase and not confidential (C4 / confidential group); a credential group only when every active type in it is live and none is confidential; new grants start with no type picked; Save re-checks every rule on the server. SQL: 14 (release notes).'
    BeforeSql  = @()
    NotesSql   = '14_eccm_release_0.3.1_notes.sql'
}
& "$PSScriptRoot\release_core.ps1" @release -SkipRelease:$SkipRelease -SkipPush:$SkipPush -SkipGuides:$SkipGuides -SkipCut:$SkipCut -Yes:$Yes -RunSql:$RunSql
