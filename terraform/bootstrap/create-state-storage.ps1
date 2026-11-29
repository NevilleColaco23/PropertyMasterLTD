<#
.SYNOPSIS
  One-time bootstrap: creates the Azure Storage account that holds the Terraform state.

.DESCRIPTION
  Deliberately OUTSIDE the main Terraform configuration, so Terraform never manages (or can destroy)
  the storage that holds its own state. Creates, idempotently (safe to re-run):
    - a separate resource group (default rg-propertymaster-tfstate)
    - a StorageV2 / Standard_LRS account: TLS 1.2, no public blob access, no shared-key (access-key) auth
    - blob versioning + soft delete for blobs and containers (30 days), so an overwritten or deleted
      state file can be recovered
    - a private container (default tfstate)
    - the "Storage Blob Data Contributor" role for the signed-in user (Azure AD auth, no access keys)
    - a CanNotDelete lock on the storage account
  and writes ../backend.hcl (gitignored) unless it already exists.

  The state contains secrets (MongoDB connection string, JWT key, Resend key, publish credentials),
  so keep the account private and limit who gets the Blob Data roles.

  Run `az login` first. This script creates Azure resources; it never runs `terraform apply`.

.EXAMPLE
  .\create-state-storage.ps1 -SubscriptionId 00000000-0000-0000-0000-000000000000
#>
param(
    [Parameter(Mandatory = $true)] [string] $SubscriptionId,
    [string] $Location = 'westeurope',
    [string] $ResourceGroup = 'rg-propertymaster-tfstate',
    # Globally unique, 3-24 lowercase letters/digits. Default is derived from the subscription id so re-runs find the same account.
    [string] $StorageAccount = ('stpmtf' + ($SubscriptionId -replace '-', '').Substring(0, 12).ToLower()),
    [string] $Container = 'tfstate',
    [int] $RetentionDays = 30
)

$ErrorActionPreference = 'Stop'

function Invoke-Az {
    # Runs az, throws if it fails, returns its output.
    $out = & az @args
    if ($LASTEXITCODE -ne 0) { throw "az $($args -join ' ') failed (exit $LASTEXITCODE)" }
    return $out
}

Write-Host "Subscription:    $SubscriptionId"
Write-Host "Resource group:  $ResourceGroup ($Location)"
Write-Host "Storage account: $StorageAccount"
Write-Host "Container:       $Container"

Invoke-Az account set --subscription $SubscriptionId | Out-Null

Write-Host "`n1/6 Resource group"
Invoke-Az group create --name $ResourceGroup --location $Location --output none

Write-Host "2/6 Storage account"
Invoke-Az storage account create `
    --name $StorageAccount --resource-group $ResourceGroup --location $Location `
    --sku Standard_LRS --kind StorageV2 --access-tier Hot `
    --min-tls-version TLS1_2 --https-only true `
    --allow-blob-public-access false --allow-shared-key-access false `
    --output none

Write-Host "3/6 Blob versioning and soft delete ($RetentionDays days)"
Invoke-Az storage account blob-service-properties update `
    --account-name $StorageAccount --resource-group $ResourceGroup `
    --enable-versioning true `
    --enable-delete-retention true --delete-retention-days $RetentionDays `
    --enable-container-delete-retention true --container-delete-retention-days $RetentionDays `
    --output none

Write-Host "4/6 Role: Storage Blob Data Contributor for the signed-in user"
$storageId = Invoke-Az storage account show --name $StorageAccount --resource-group $ResourceGroup --query id --output tsv
$userId = Invoke-Az ad signed-in-user show --query id --output tsv
Invoke-Az role assignment create `
    --assignee-object-id $userId --assignee-principal-type User `
    --role 'Storage Blob Data Contributor' --scope $storageId --output none

Write-Host "5/6 Private container (role assignments can take a few minutes to apply, so this retries)"
$created = $false
for ($attempt = 1; $attempt -le 12 -and -not $created; $attempt++) {
    & az storage container create --name $Container --account-name $StorageAccount `
        --auth-mode login --public-access off --output none 2>$null
    if ($LASTEXITCODE -eq 0) { $created = $true }
    else { Write-Host "   attempt $attempt/12 not yet allowed, waiting 15s..."; Start-Sleep -Seconds 15 }
}
if (-not $created) { throw "Could not create container '$Container'. Check the role assignment and re-run the script." }

Write-Host "6/6 Delete lock on the storage account"
Invoke-Az lock create --name 'protect-terraform-state' --lock-type CanNotDelete `
    --resource-group $ResourceGroup --resource-name $StorageAccount `
    --resource-type Microsoft.Storage/storageAccounts --output none

$backendFile = Join-Path $PSScriptRoot '..\backend.hcl'
if (Test-Path $backendFile) {
    Write-Host "`n$backendFile already exists, left unchanged."
} else {
    @"
resource_group_name  = "$ResourceGroup"
storage_account_name = "$StorageAccount"
container_name       = "$Container"
"@ | Set-Content -Path $backendFile -Encoding ascii
    Write-Host "`nWrote $backendFile (gitignored)."
}

Write-Host "`nDone. Next: back up the local state, then run 'terraform init -migrate-state -backend-config=backend.hcl' (see terraform/README.md)."
