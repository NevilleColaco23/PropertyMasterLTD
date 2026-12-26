variable "subscription_id" {
  description = "Azure subscription id to deploy into."
  type        = string
}

variable "location" {
  description = "Azure region for the resource group and API. Pick the one closest to your MongoDB Atlas cluster."
  type        = string
  default     = "francecentral"
}

variable "swa_location" {
  description = "Static Web Apps are only available in a few regions (westus2, centralus, eastus2, westeurope, eastasia)."
  type        = string
  default     = "westeurope"
}

variable "name_prefix" {
  description = "Short prefix for resource names. Web app names must be globally unique."
  type        = string
  default     = "propertymaster"
}

variable "dotnet_version" {
  description = "Runtime for the API. Must match the target framework of WebApi."
  type        = string
  default     = "10.0"
}

variable "app_service_sku" {
  description = "F1 is free (no always-on, cold starts). Use B1 (~USD 13/month) to avoid cold starts."
  type        = string
  default     = "F1"
}

variable "budget_amount" {
  description = "Monthly budget in USD for the resource group. Alerts only, it does not stop spending."
  type        = number
  default     = 5
}

variable "budget_alert_emails" {
  description = "Email addresses that receive budget alerts."
  type        = list(string)
}

variable "start_date" {
  description = "First day of the budget period, must be the first of a month (YYYY-MM-01T00:00:00Z)."
  type        = string
  default     = "2026-12-01T00:00:00Z"
}

# ---- App settings for the API (secrets: pass via terraform.tfvars or TF_VAR_*, never commit) ----

variable "mongodb_connection_string" {
  type      = string
  sensitive = true
}

variable "jwt_signing_key_base64" {
  type      = string
  sensitive = true
}

variable "resend_api_key" {
  type      = string
  sensitive = true
  default   = ""
}

variable "two_factor_encryption_key" {
  description = "Encrypts the authenticator keys of two-step login: 32 random bytes in base64. Every API on the same database needs the same value. Empty = the setting is not added and nobody can switch two-step login on."
  type        = string
  sensitive   = true
  default     = ""
}

variable "guest_password" {
  type      = string
  sensitive = true
  default   = ""
}

# ---- AI booking assistant (Azure OpenAI) ----
# The Azure OpenAI resource (propmas-openai) and its deployment were created by hand in the portal and are NOT managed
# here: Terraform only passes their endpoint and deployment name to the API. See docs/assistant.md.

variable "ai_api_key" {
  description = "Azure OpenAI key for the assistant. Pass it as TF_VAR_ai_api_key, never commit it. Empty = the AI settings are not added to the API."
  type        = string
  sensitive   = true
  default     = ""
}

variable "ai_endpoint" {
  type    = string
  default = "https://propmas-openai.openai.azure.com/"
}

variable "ai_deployment_name" {
  type    = string
  default = "pm-assistant"
}

variable "ai_max_output_tokens" {
  description = "AI__MaxOutputTokens. gpt-5 reasoning models count their hidden reasoning against this limit, so it needs headroom."
  type        = number
  default     = 1500
}

variable "ai_query_suggest_max_output_tokens" {
  description = "AI__QuerySuggestMaxOutputTokens. The same limit for the Query Builder's plain English box, whose prompt is longer."
  type        = number
  default     = 3000
}

variable "email_from" {
  type    = string
  default = "onboarding@resend.dev"
}

variable "tags" {
  type = map(string)
  default = {
    project    = "property-master"
    managed_by = "terraform"
  }
}

variable "app_location" {
  description = "Region for the App Service plan and API. Separate from `location` because free-tier (F1) quota is per region and many regions have a quota of 0 on new subscriptions."
  type        = string
  default     = "belgiumcentral"
}

variable "allow_preview_origins" {
  description = "Let pull request preview environments of the Static Web App call the (production) API by allowing their hostnames in CORS. Off by default: previews would run unmerged frontend code against the production API and database."
  type        = bool
  default     = false
}

variable "subscription_budget_amount" {
  description = "Monthly budget in USD for the whole subscription. Alerts only, it does not stop spending."
  type        = number
  default     = 10
}

variable "custom_domain" {
  description = "Custom hostname for the frontend, e.g. www.propertymasterpro.com.de. Empty = only the azurestaticapps.net address. Create its CNAME record before applying."
  type        = string
  default     = ""
}

# ---- Activity logs through Service Bus (servicebus.tf, function.tf) ----

variable "function_location" {
  description = "Region for the Service Bus namespace, the Function and its storage. belgiumcentral is where the API runs and a few ms from the Atlas cluster (westeurope), which doesn't accept new resources on this subscription."
  type        = string
  default     = "belgiumcentral"
}

variable "activity_log_queue_name" {
  description = "Service Bus queue for activity logs. The API and the Function both get it as ServiceBus__AccessLogQueueName."
  type        = string
  default     = "activity-log"
}

variable "function_maximum_instance_count" {
  description = "Most Flex Consumption instances the Function may scale out to (1-1000). Logs may arrive late, so one is enough."
  type        = number
  default     = 1
}

variable "function_logs_daily_cap_gb" {
  description = "Daily ingestion cap for the Function's Application Insights / Log Analytics, in GB."
  type        = number
  default     = 0.1
}

variable "function_mongodb_connection_string" {
  description = "MongoDB connection string for the Function. Empty = the API's (mongodb_connection_string). A separate Atlas user is better."
  type        = string
  sensitive   = true
  default     = ""
}

variable "mongodb_database_name" {
  description = "Database the Function writes to. Must match the API's AppSettings:MongoDbDatabaseName."
  type        = string
  default     = "ListingDB"
}

variable "enable_api_service_bus" {
  description = "Give the API the Service Bus connection string, so it sends activity logs to the queue. Leave false until the Function is deployed and tested; false = the API writes logs straight to MongoDB."
  type        = bool
  default     = false
}

variable "enable_github_oidc" {
  description = "Create the user-assigned identity that GitHub Actions (master branch) uses to deploy the Function."
  type        = bool
  default     = false
}

variable "github_repository" {
  description = "owner/name of the GitHub repository allowed to deploy the Function (OIDC subject)."
  type        = string
  default     = "NevilleColaco23/PropertyMasterLTD"
}

variable "ai_embedding_deployment_name" {
  description = "AI__EmbeddingDeploymentName: the Azure OpenAI deployment of text-embedding-3-large, created by hand in the portal. Empty = no document questions (the assistant works as before)."
  type        = string
  default     = ""
}
