<#
.SYNOPSIS
  Wires PMS Assistant NVIDIA settings on Azure App Service from Key Vault.

.DESCRIPTION
  App Service reads configuration keys Assistant:Enabled and Assistant:Nvidia:*
  (double-underscore env form). Secrets stay in Key Vault; this script only
  sets Key Vault references on the web app. Does not print secret values.

  Required secrets in the vault (create if missing, then set values privately):
    - Assistant--Nvidia--ApiKey
    - Assistant--Nvidia--Model   (optional; can be a plain app setting instead)

.PARAMETER ResourceGroup
  Azure resource group of the App Service.

.PARAMETER WebAppName
  App Service name (e.g. project-api).

.PARAMETER KeyVaultName
  Key Vault that holds Assistant--Nvidia--ApiKey (and optionally Model).

.PARAMETER Model
  NVIDIA model id to set as a plain app setting when the Model secret is absent.
  Leave empty to skip Model if neither secret nor this value is provided.

.PARAMETER Enable
  When set, also sets Assistant__Enabled=true.
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Mandatory = $true)]
    [string] $ResourceGroup,

    [Parameter(Mandatory = $true)]
    [string] $WebAppName,

    [Parameter(Mandatory = $true)]
    [string] $KeyVaultName,

    [string] $Model = '',

    [switch] $Enable
)

$ErrorActionPreference = 'Stop'

function Get-SecretUri([string] $vault, [string] $secretName) {
    $id = az keyvault secret show --vault-name $vault --name $secretName --query id -o tsv 2>$null
    if (-not $id) {
        throw "Key Vault secret '$secretName' was not found in vault '$vault'."
    }
    return $id
}

Write-Host "Resolving Key Vault secret URIs (values are not printed)..."
$apiKeyUri = Get-SecretUri -vault $KeyVaultName -secretName 'Assistant--Nvidia--ApiKey'

$settings = @(
    "Assistant__Nvidia__ApiKey=@Microsoft.KeyVault(SecretUri=$apiKeyUri)",
    "Assistant__Nvidia__BaseUrl=https://integrate.api.nvidia.com/v1",
    "Assistant__Nvidia__TimeoutSeconds=60"
)

$modelSecret = az keyvault secret show --vault-name $KeyVaultName --name 'Assistant--Nvidia--Model' --query id -o tsv 2>$null
if ($modelSecret) {
    $settings += "Assistant__Nvidia__Model=@Microsoft.KeyVault(SecretUri=$modelSecret)"
}
elseif ($Model) {
    $settings += "Assistant__Nvidia__Model=$Model"
}
else {
    Write-Warning "No Assistant--Nvidia--Model secret and no -Model value; leaving Model unset."
}

if ($Enable) {
    $settings += 'Assistant__Enabled=true'
}

if ($PSCmdlet.ShouldProcess($WebAppName, 'Set App Service Key Vault references for Assistant')) {
    az webapp config appsettings set `
        --resource-group $ResourceGroup `
        --name $WebAppName `
        --settings @settings | Out-Null
    Write-Host "Configured Assistant NVIDIA Key Vault references on $WebAppName."
}
