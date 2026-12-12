# ---------------- Activity logs: AccessLogFunction (Flex Consumption) ----------------
# Reads the activity-log queue in batches and bulk-inserts into MongoDB Atlas. Flex Consumption, 512 MB, no
# always-ready instances, at most `function_maximum_instance_count` instances: it scales to zero when the queue is
# empty and is billed on demand only. It signs in to Service Bus and to its storage with its managed identity, so
# no Service Bus or storage key is in its settings; its only secret setting is the MongoDB connection string.
#
# Atlas: Flex Consumption has no fixed outbound IP addresses, so Atlas Network Access must allow 0.0.0.0/0 (as it
# does for the API). A NAT gateway with a static IP would cost about USD 35/month; Atlas private endpoints need M10+.

resource "azurerm_storage_account" "function" {
  name                            = "st${replace(var.name_prefix, "-", "")}fn"
  resource_group_name             = azurerm_resource_group.rg.name
  location                        = var.function_location
  account_tier                    = "Standard"
  account_replication_type        = "LRS"
  min_tls_version                 = "TLS1_2"
  https_traffic_only_enabled      = true
  allow_nested_items_to_be_public = false
  tags                            = var.tags
}

# The Function's deployment package
resource "azurerm_storage_container" "function_deploy" {
  name                  = "deployment"
  storage_account_id    = azurerm_storage_account.function.id
  container_access_type = "private"
}

resource "azurerm_service_plan" "function" {
  name                = "plan-${var.name_prefix}-fn"
  resource_group_name = azurerm_resource_group.rg.name
  location            = var.function_location
  os_type             = "Linux"
  sku_name            = "FC1" # Flex Consumption
  tags                = var.tags
}

# Application Insights for the Function's logs, capped at 0.1 GB/day (inside the free monthly allowance)
resource "azurerm_log_analytics_workspace" "function" {
  name                = "log-${var.name_prefix}-fn"
  resource_group_name = azurerm_resource_group.rg.name
  location            = var.function_location
  sku                 = "PerGB2018"
  retention_in_days   = 30
  daily_quota_gb      = var.function_logs_daily_cap_gb
  tags                = var.tags
}

resource "azurerm_application_insights" "function" {
  name                 = "appi-${var.name_prefix}-fn"
  resource_group_name  = azurerm_resource_group.rg.name
  location             = var.function_location
  workspace_id         = azurerm_log_analytics_workspace.function.id
  application_type     = "web"
  daily_data_cap_in_gb = var.function_logs_daily_cap_gb
  retention_in_days    = 30 # same as the workspace; up to 31 days is free
  tags                 = var.tags
}

resource "azurerm_function_app_flex_consumption" "activity_log" {
  name                = "${var.name_prefix}-activitylog"
  resource_group_name = azurerm_resource_group.rg.name
  location            = var.function_location
  service_plan_id     = azurerm_service_plan.function.id
  https_only          = true
  tags                = var.tags

  runtime_name           = "dotnet-isolated"
  runtime_version        = "10.0"
  instance_memory_in_mb  = 512
  maximum_instance_count = var.function_maximum_instance_count
  # No always_ready block: zero always-ready instances

  storage_container_type      = "blobContainer"
  storage_container_endpoint  = "${azurerm_storage_account.function.primary_blob_endpoint}${azurerm_storage_container.function_deploy.name}"
  storage_authentication_type = "SystemAssignedIdentity"

  # Deploy with Microsoft Entra (OIDC or az login), not a publish profile
  webdeploy_publish_basic_authentication_enabled = false

  identity {
    type = "SystemAssigned"
  }

  site_config {
    application_insights_connection_string = azurerm_application_insights.function.connection_string
    minimum_tls_version                    = "1.2"
  }

  app_settings = {
    # Host storage through the managed identity (no key). The azurerm provider (4.x) otherwise writes its own
    # AzureWebJobsStorage connection string with an empty AccountKey; the host prefers it over __accountName and
    # every storage call fails with 403 (no trigger sync, so the queue is never read). Empty = use the identity.
    "AzureWebJobsStorage"              = ""
    "AzureWebJobsStorage__accountName" = azurerm_storage_account.function.name
    # The trigger's connection "ServiceBusConnection", through the managed identity
    "ServiceBusConnection__fullyQualifiedNamespace" = "${azurerm_servicebus_namespace.logs.name}.servicebus.windows.net"
    # The same setting name the API uses, so they can't point at different queues
    "ServiceBus__AccessLogQueueName"   = azurerm_servicebus_queue.activity_log.name
    "MONGODB_URI"                      = var.function_mongodb_connection_string != "" ? var.function_mongodb_connection_string : var.mongodb_connection_string
    "AppSettings__MongoDbDatabaseName" = var.mongodb_database_name
  }
}

# ---- What the Function's identity may do ----

resource "azurerm_role_assignment" "function_storage_blob" {
  scope                = azurerm_storage_account.function.id
  role_definition_name = "Storage Blob Data Owner" # host storage (AzureWebJobsStorage) and the deployment package
  principal_id         = azurerm_function_app_flex_consumption.activity_log.identity[0].principal_id
}

resource "azurerm_role_assignment" "function_storage_table" {
  scope                = azurerm_storage_account.function.id
  role_definition_name = "Storage Table Data Contributor" # the host's diagnostic events
  principal_id         = azurerm_function_app_flex_consumption.activity_log.identity[0].principal_id
}

resource "azurerm_role_assignment" "function_servicebus_receive" {
  scope                = azurerm_servicebus_queue.activity_log.id
  role_definition_name = "Azure Service Bus Data Receiver" # receive, complete, dead-letter; not send or manage
  principal_id         = azurerm_function_app_flex_consumption.activity_log.identity[0].principal_id
}

resource "azurerm_role_assignment" "function_servicebus_read" {
  scope                = azurerm_servicebus_namespace.logs.id
  role_definition_name = "Reader" # Microsoft.ServiceBus/namespaces/*/read, which the scaler uses to see the queue length
  principal_id         = azurerm_function_app_flex_consumption.activity_log.identity[0].principal_id
}

# ---- GitHub Actions deployment (OIDC): off until enable_github_oidc = true ----
# A user-assigned identity that only the workflow on `master` of var.github_repository can sign in as (no secret
# stored in GitHub), allowed to deploy to this Function App only.

resource "azurerm_user_assigned_identity" "github_deploy" {
  count               = var.enable_github_oidc ? 1 : 0
  name                = "id-${var.name_prefix}-github-deploy"
  resource_group_name = azurerm_resource_group.rg.name
  location            = var.function_location
  tags                = var.tags
}

resource "azurerm_federated_identity_credential" "github_master" {
  count     = var.enable_github_oidc ? 1 : 0
  name      = "github-master"
  parent_id = azurerm_user_assigned_identity.github_deploy[0].id
  audience  = ["api://AzureADTokenExchange"]
  issuer    = "https://token.actions.githubusercontent.com"
  subject   = "repo:${var.github_repository}:ref:refs/heads/master"
}

resource "azurerm_role_assignment" "github_deploy_function" {
  count                = var.enable_github_oidc ? 1 : 0
  scope                = azurerm_function_app_flex_consumption.activity_log.id
  role_definition_name = "Website Contributor"
  principal_id         = azurerm_user_assigned_identity.github_deploy[0].principal_id
}
