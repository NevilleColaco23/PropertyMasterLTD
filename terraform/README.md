# Terraform: Property Master on Azure (low cost)

Creates: resource group, App Service plan (F1 free by default) + Linux web app for the API, a free
Static Web App for the Angular app, and a monthly budget with email alerts. For activity logs: a Service Bus
namespace (Basic) with one queue, and `AccessLogFunction` on Flex Consumption with its storage account and
Application Insights (see [Activity logs](#activity-logs-service-bus-and-the-function)).
MongoDB stays on Atlas (not managed here).

**State is currently LOCAL** (`terraform/terraform.tfstate`, gitignored): the remote-state storage described in
[Remote state](#remote-state) has not been created, and there is no `backend.hcl`. See
[Working with the local state](#working-with-the-local-state) for how to plan and apply.

## Working with the local state

`providers.tf` declares the `azurerm` backend, so `terraform init` alone asks for `backend.hcl`. Until the remote
state exists, use a temporary local-backend override (gitignored: `terraform/*_override.tf`):

```powershell
cd terraform
# 1. Back up the state OUTSIDE the repo (it holds secrets) before every apply
$b = "$HOME\tfstate-backups\$(Get-Date -Format yyyyMMdd-HHmmss)"; mkdir $b | Out-Null
copy terraform.tfstate*, terraform.tfvars $b
# 2. Local backend for this run
Set-Content backend_override.tf "terraform {`n  backend `"local`" {}`n}" -Encoding ascii
terraform init -reconfigure
terraform plan -out tfplan        # read it: anything to change or destroy that you didn't intend? stop
terraform apply tfplan
# 3. Clean up
Remove-Item backend_override.tf, tfplan
```

`terraform.tfstate*`, `*.tfvars`, `tfplan`, `*.tfplan` and `*_override.tf` are all gitignored. Keep the backups
outside the repo (the folder above is in your user profile).

## Remote state

State lives in a private blob (`propertymaster.tfstate`) in a storage account that is created **outside**
this configuration, by `terraform/bootstrap/`, so Terraform never manages (or can destroy) its own state
storage. The state contains secrets (MongoDB connection string, JWT key, Resend key, Azure OpenAI key, publish credentials),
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

## Activity logs: Service Bus and the Function

`servicebus.tf` and `function.tf` create (all in `function_location`, default `belgiumcentral`, next to the API and
a few ms from Atlas in westeurope; westeurope itself refuses new resources on this subscription, "region not accepting
new customers"):

| Resource | Name | Notes |
|---|---|---|
| Service Bus namespace, Basic | `sb-propertymaster-logs` | per-operation billing, no base fee |
| Queue | `activity-log` | lock 5 min, 10 deliveries then dead-letter, 14-day TTL then dead-letter |
| Queue key `api-send` | | send only; the API's connection string |
| Storage account | `stpropertymasterfn` | the Function's host storage and deployment package |
| Flex Consumption plan + Function App | `plan-propertymaster-fn`, `propertymaster-activitylog` | .NET 10, 512 MB, no always-ready instances, at most `function_maximum_instance_count` (1) |
| Log Analytics + Application Insights | `log-propertymaster-fn`, `appi-propertymaster-fn` | capped at `function_logs_daily_cap_gb` (0.1 GB/day) |
| Role assignments | | the Function's managed identity: Storage Blob Data Owner + Storage Table Data Contributor (storage), Azure Service Bus Data Receiver (queue), Reader (namespace, for scaling) |
| GitHub deploy identity (only with `enable_github_oidc = true`) | `id-propertymaster-github-deploy` | OIDC for `master` of `github_repository`; Website Contributor on the Function App only |

The Function signs in to Service Bus and storage with its managed identity; its only secret setting is
`MONGODB_URI` (`function_mongodb_connection_string`, or the API's when empty: a separate Atlas user is better).
Flex Consumption has no fixed outbound IP, so Atlas Network Access must allow `0.0.0.0/0`.

Rollout, one step at a time (each `apply` after reviewing its plan):

1. `apply` with the defaults: creates the resources above. The API is not changed (`enable_api_service_bus = false`).
2. Run `scripts/mongo/fixes/Create-ActivityLog-MessageId-Index.js` against Atlas.
3. Deploy the Function (by hand, see `AccessLogFunction/README.md`, or set `enable_github_oidc = true`, `apply`,
   set the GitHub variables listed in `.github/workflows/deploy-function.yml` and run that workflow).
4. Test: send a valid message and an invalid one to the queue (Service Bus Explorer in the portal). The valid one
   must appear in `UserActivityLogs`, the invalid one in the dead-letter queue with reason `InvalidActivityLog`.
5. Set `enable_api_service_bus = true` and `apply`: the only change is two API app settings
   (`ServiceBus__ConnectionString`, `ServiceBus__AccessLogQueueName`), which restarts the API.

To switch back, set `enable_api_service_bus = false` and `apply`: the API writes to MongoDB directly again.

## Cost guardrails
- Budget alerts (default USD 5/month) only notify; they do not stop spending.
- `terraform destroy` removes everything created here.
