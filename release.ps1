# Deploys eccm-web to Azure: builds the image in Azure (az acr build, no local Docker needed), points the container app at it
# and sets the app settings and the release info (ECCM_RELEASE_*: shown in the side rail and on Admin > Release log).
# Normally called by release_vXYZ.ps1 (release_core.ps1); on its own: release.bat -Notes "text"
#   -Notes "text"      note kept on the container app (ECCM_RELEASE_NOTES)
#   -Acr name          container registry, when it is not in rg-eccm-web
#   -AllowDirty        deploy with uncommitted changes (the commit shown then does not match the code)
# Needs: az CLI signed in (az login), git. One-time Azure setup first: ..\documentation\web app\azure_setup.ps1
param(
    [string]$Notes = "",
    [string]$Acr = "",
    [switch]$AllowDirty
)
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

# ---- names (same as azure_setup.ps1)
$rg = "rg-eccm-web"; $app = "eccm-web"; $identityName = "eccm-web"; $appReg = "ECCM Web"
$sqlServer = "amspecopsapps.database.windows.net"; $database = "AmSpecApps"
$blobUrl = "https://appeccmst.blob.core.windows.net"
$accessGroupId = "56e4acf4-ee44-435c-a9ba-a6d8075a5843"   # ECCM_App_Access
$adminGroupId  = "5d2f0201-7aeb-41cd-a59e-ad6b34e5e33e"   # ECCM_App_Admins

function AzOut {
    $out = & az @args
    if ($LASTEXITCODE -ne 0) { throw "az $($args -join ' ') failed (exit $LASTEXITCODE)" }
    ($out -join "`n").Trim()
}
function AzRun {
    & az @args
    if ($LASTEXITCODE -ne 0) { throw "az $($args -join ' ') failed (exit $LASTEXITCODE)" }
}

# ---- what is deployed
$who = AzOut account show --query user.name -o tsv
$tenant = AzOut account show --query tenantId -o tsv
if (-not $AllowDirty -and (git status --porcelain)) {
    throw "Uncommitted changes. Commit first (release_vXYZ.bat does it), or use -AllowDirty."
}
$commit = (git rev-parse --short HEAD).Trim()
$proj = [xml](Get-Content "Eccm.Web\Eccm.Web.csproj")
$version = ($proj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
$tag = "$version-$commit-" + (Get-Date -Format "yyyyMMddHHmm")
Write-Host "Deploying eccm-web $tag as $who"

# ---- registry
if (-not $Acr) { $Acr = AzOut acr list -g $rg --query "[0].name" -o tsv }
if (-not $Acr) { throw "No container registry in $rg. Run ..\documentation\web app\azure_setup.ps1 first, or release.ps1 -Acr <name>." }
$acrId = AzOut acr show -n $Acr --query id -o tsv

Write-Host "Building image eccm-web:$tag in $Acr ..."
AzRun acr build -r $Acr -t "eccm-web:$tag" -f Dockerfile .

# ---- container app: identity pulls the image, ingress port, settings, new revision
$id = (AzOut identity show -g $rg -n $identityName -o json) | ConvertFrom-Json
# (no parentheses in the query: az.cmd passes them to cmd.exe, which stops with "-o was unexpected at this time")
$pulls = AzOut role assignment list --assignee $id.principalId --scope $acrId --role AcrPull --query "[].id" -o tsv
if ([string]::IsNullOrWhiteSpace($pulls)) {
    Write-Host "Giving identity $identityName the AcrPull role on $Acr ..."
    AzRun role assignment create --assignee-object-id $id.principalId --assignee-principal-type ServicePrincipal --role AcrPull --scope $acrId
}
AzRun containerapp registry set -n $app -g $rg --server "$Acr.azurecr.io" --identity $id.id
AzRun containerapp ingress update -n $app -g $rg --target-port 8080

$clientId = AzOut ad app list --display-name $appReg --query "[0].appId" -o tsv
if (-not $clientId) { throw "Entra app registration '$appReg' not found: run azure_setup.ps1 -Steps 4." }
$cs = "Server=tcp:$sqlServer,1433;Database=$database;Authentication=Active Directory Managed Identity;User Id=$($id.clientId);Encrypt=True;TrustServerCertificate=False;Connect Timeout=30;Application Name=ECCM Web"
$settings = @(
    "ASPNETCORE_ENVIRONMENT=Production",
    "Eccm__AuthMode=Entra",
    "AzureAd__TenantId=$tenant",
    "AzureAd__ClientId=$clientId",
    "Eccm__AccessGroupId=$accessGroupId",
    "Eccm__AdminGroupId=$adminGroupId",
    "ConnectionStrings__Eccm=$cs",
    "Eccm__ManagedIdentityClientId=$($id.clientId)",
    "AZURE_CLIENT_ID=$($id.clientId)",              # DefaultAzureCredential (blob storage) signs in with the user-assigned identity
    "Eccm__BlobAccountUrl=$blobUrl",
    "TZ=America/Chicago",
    "ECCM_RELEASE_VERSION=$version",
    "ECCM_RELEASE_COMMIT=$commit",
    "ECCM_RELEASE_IMAGE=eccm-web:$tag",
    "ECCM_RELEASED_BY=$who",
    "ECCM_RELEASE_NOTES=$Notes"
)
AzRun containerapp update -n $app -g $rg --image "$Acr.azurecr.io/eccm-web:$tag" --set-env-vars @settings

$fqdn = AzOut containerapp show -n $app -g $rg --query properties.configuration.ingress.fqdn -o tsv
$rev = AzOut containerapp show -n $app -g $rg --query properties.latestRevisionName -o tsv
Write-Host ""
Write-Host "Deployed $tag as revision $rev"
Write-Host "https://$fqdn/"
Write-Host "Entra app '$appReg' needs the redirect URI https://$fqdn/signin-oidc (azure_setup.ps1 step 4 sets it)."
