# Terraform: Property Master on Azure (low cost)

Creates: resource group, App Service plan (F1 free by default) + Linux web app for the API, a free
Static Web App for the Angular app, and a monthly budget with email alerts. No Service Bus.
MongoDB stays on Atlas (not managed here). State is **remote**, in an Azure Storage blob (see [Remote state](#remote-state)).

## Remote state

State lives in a private blob (`propertymaster.tfstate`) in a storage account that is created **outside**
this configuration, by `terraform/bootstrap/`, so Terraform never manages (or can destroy) its own state
storage. The state contains secrets (MongoDB connection string, JWT key, Resend key, publish credentials),
so the account has no public access and no access keys: you sign in with `az login` and need the
**Storage Blob Data Contributor** role on it. Blob versioning and soft delete (30 days) are on, so an
overwritten or deleted state can be recovered.

### 1. Create the state storage (once)
```powershell
az login
cd terraform
.\bootstrap\create-state-storage.ps1 -SubscriptionId <subscription-id>   # optional: -Location, -StorageAccount ...
```
The script is idempotent and also writes `terraform/backend.hcl` (gitignored). The same thing by hand:
```powershell
$sub = "<subscription-id>"; $rg = "rg-propertymaster-tfstate"; $loc = "westeurope"
$sa = "stpmtf<12 lowercase letters/digits>"   # globally unique, 3-24 chars
az account set --subscription $sub
az group create --name $rg --location $loc
az storage account create --name $sa --resource-group $rg --location $loc --sku Standard_LRS --kind StorageV2 `
  --min-tls-version TLS1_2 --https-only true --allow-blob-public-access false --allow-shared-key-access false
# Versioning + soft delete (recoverable state):
az storage account blob-service-properties update --account-name $sa --resource-group $rg `
  --enable-versioning true `
  --enable-delete-retention true --delete-retention-days 30 `
  --enable-container-delete-retention true --container-delete-retention-days 30
# Access by Azure AD role (no keys). Role assignments can take a few minutes to apply.
$sid = az storage account show --name $sa --resource-group $rg --query id -o tsv
az role assignment create --assignee-object-id (az ad signed-in-user show --query id -o tsv) `
  --assignee-principal-type User --role "Storage Blob Data Contributor" --scope $sid
az storage container create --name tfstate --account-name $sa --auth-mode login --public-access off
az lock create --name protect-terraform-state --lock-type CanNotDelete --resource-group $rg `
  --resource-name $sa --resource-type Microsoft.Storage/storageAccounts
```
Then copy `backend.hcl.example` to `backend.hcl` and fill in the resource group, storage account and container.

### 2. Move an existing local state into it (once)
1. **Back up first.** Copy the local state somewhere outside the repo:
   ```powershell
   $b = "$HOME\tfstate-backup-$(Get-Date -Format yyyyMMdd-HHmm)"
   mkdir $b; copy terraform.tfstate*, .terraform.lock.hcl $b
   ```
2. `terraform init -migrate-state -backend-config=backend.hcl`, and answer **yes** when asked to copy the existing state to the new backend.
3. `terraform plan` must report **No changes**. If it does not, do not apply: compare with the backup and
   check that `terraform.tfvars` is the one you applied with. (Differences from `.tf` edits made since your last apply are expected, so for a clean check plan from the commit you last applied.)
4. Check the blob exists: `az storage blob list --account-name <sa> --container-name tfstate --auth-mode login -o table`.
5. Keep the backup until a few plans and applies have worked from the remote state, then delete the local `terraform.tfstate*`.

On a new machine: `az login`, copy `backend.hcl.example` to `backend.hcl` (fill in), then `terraform init -backend-config=backend.hcl`.
Terraform locks the state with a blob lease while it runs, so two runs cannot overwrite each other.
To recover an older state, restore a previous blob version (portal: container, then `propertymaster.tfstate`, then Versions).

## First-time setup
```powershell
az login
az account set --subscription <subscription-id>
cd terraform
copy terraform.tfvars.example terraform.tfvars   # fill in values; never commit this file
# state storage: see "Remote state" above (bootstrap once; it creates backend.hcl)
terraform init -backend-config=backend.hcl
terraform plan -out tfplan                        # review before applying
terraform apply tfplan
```

## After `apply`
1. **API URL**: `terraform output -raw api_url`. Put `<that url>/api/v1` in
   `app/src/app/environments/environment.prod.ts` (`apiUrl`).
2. **GitHub variable** `AZURE_WEBAPP_NAME` = `terraform output -raw api_app_name`.
3. **GitHub secret** `AZURE_WEBAPP_PUBLISH_PROFILE`:
   `az webapp deployment list-publishing-profiles --name <api app name> --resource-group rg-propertymaster --xml`
   (paste the whole XML).
4. **GitHub secret** `AZURE_STATIC_WEB_APPS_API_TOKEN` = `terraform output -raw static_web_app_api_token`.
5. Merge or push to `master` (this triggers production deployment, so do it deliberately), or run the workflows manually from the Actions tab.
6. Add the new frontend URL (`terraform output -raw frontend_url`) to Atlas / Google OAuth settings if used.

## Switching to another Azure account
Change `subscription_id` (and `name_prefix` if the names are taken), run the bootstrap script for the new
subscription and point `backend.hcl` at the new storage account (then `terraform init -reconfigure
-backend-config=backend.hcl`, so the old subscription's state is not reused), and repeat the steps above.
Data is in Atlas, so nothing is lost. The state storage lives in the subscription it was created in: if you
lose that account you lose the state, but the resources it described are gone with it.

## Cost guardrails
- Budget alerts (default USD 5/month) only notify; they do not stop spending.
- `terraform destroy` removes everything created here.
