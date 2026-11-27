<#
  ECCM 0.2.0 - upload the Help guides (Letter PDFs) to Blob storage, container eccm-guides on appeccmst.
  The app streams them through /guides/user-guide and /guides/cheat-sheet (any signed-in account).
  File names carry no version: uploading again replaces the guide and the links in the app never change.

  Needs: Azure CLI (az login) as an account with Storage Blob Data Contributor on appeccmst.
  Usage: .\upload_guides.ps1                      (PDFs from ..\documentation\guides)
         .\upload_guides.ps1 -Folder C:\path -DryRun
#>
param(
    [string]$Folder = (Join-Path $PSScriptRoot "..\documentation\guides"),
    [string]$Account = "appeccmst",
    [string]$Container = "eccm-guides",
    [switch]$DryRun
)
$ErrorActionPreference = "Stop"
$files = @("ECCM - User Guide (Letter).pdf", "ECCM - Cheat Sheet (Letter).pdf")

if (-not $DryRun) {
    az storage container create --account-name $Account --name $Container --auth-mode login --public-access off | Out-Null
}
foreach ($f in $files) {
    $path = Join-Path $Folder $f
    if (-not (Test-Path $path)) { Write-Warning "Missing: $path (skipped)"; continue }
    Write-Host "Upload $f -> $Account/$Container"
    if (-not $DryRun) {
        az storage blob upload --account-name $Account --container-name $Container --name $f --file $path `
            --content-type "application/pdf" --overwrite --auth-mode login | Out-Null
    }
}
Write-Host "Done."
