resource "azurerm_resource_group" "rg" {
  name     = "rg-${var.name_prefix}"
  location = var.location
  tags     = var.tags
}

# ---------------- API (WebApi) ----------------

resource "azurerm_service_plan" "api" {
  name                = "plan-${var.name_prefix}"
  resource_group_name = azurerm_resource_group.rg.name
  location            = var.app_location
  os_type             = "Linux"
  sku_name            = var.app_service_sku
  tags                = var.tags
}

resource "azurerm_linux_web_app" "api" {
  name                = "${var.name_prefix}-api"
  resource_group_name = azurerm_resource_group.rg.name
  location            = var.app_location
  service_plan_id     = azurerm_service_plan.api.id
  https_only          = true
  tags                = var.tags

  # App Service file-system logging, already enabled on the live app (view it with "Log stream" in the
  # portal). It is declared here so a Terraform apply does not switch it off.
  logs {
    detailed_error_messages = false
    failed_request_tracing  = false

    application_logs {
      file_system_level = "Information"
    }

    http_logs {
      file_system {
        retention_in_days = 3
        retention_in_mb   = 100
      }
    }
  }

  site_config {
    always_on           = var.app_service_sku == "F1" || var.app_service_sku == "D1" ? false : true
    minimum_tls_version = "1.2"

    application_stack {
      dotnet_version = var.dotnet_version
    }
  }

  # Same keys the deploy-API workflow sets today. Service Bus is added only when enable_api_service_bus is true;
  # without ServiceBus__ConnectionString the API writes activity logs directly to MongoDB.
  app_settings = merge({
    "ConnectionStrings__MongoDb"                  = var.mongodb_connection_string
    "AuthenticationSettings__JwtSigningKeyBase64" = var.jwt_signing_key_base64
    "Resend__ApiKey"                              = var.resend_api_key
    "GuestSettings__Password"                     = var.guest_password
    "Email__From"                                 = var.email_from
    # Links in emails (account activation etc.) point here: the custom domain when one is set.
    "FrontendSettings__BaseUrl" = local.frontend_url
    # The Static Web App hostname is not in appsettings.json's CORS list (localhost only). Index 20 appends
    # to it without overwriting the existing entries.
    "CorsSettings__AllowedOrigins__20" = "https://${azurerm_static_web_app.web.default_host_name}"
    # Our app's generated subdomain ("mango-hill-0174c7e10" from "mango-hill-0174c7e10.4.azurestaticapps.net").
    # When non-empty the API also accepts https://<prefix>-<PR number>.<region>[.<n>].azurestaticapps.net.
    "CorsSettings__StaticWebAppPreviewPrefix" = var.allow_preview_origins ? split(".", azurerm_static_web_app.web.default_host_name)[0] : ""
    "ASPNETCORE_ENVIRONMENT"                  = "Production"
    }, var.custom_domain == "" ? {} : {
    # The custom domain is a second origin; the azurestaticapps.net address (index 20) keeps working.
    "CorsSettings__AllowedOrigins__21" = "https://${var.custom_domain}"
    }, var.two_factor_encryption_key == "" ? {} : {
    # Two-step login (docs/two-step-login.md). Never change it while users have two-step login on.
    "TwoFactor__EncryptionKey" = var.two_factor_encryption_key
    }, var.ai_api_key == "" ? {} : {
    # AI booking assistant on the hand-made Azure OpenAI resource. Only added when the key is supplied
    # (TF_VAR_ai_api_key): without AI__Provider the API would default to Ollama on localhost. Who may use the
    # assistant is still controlled by the Admin Settings, which stay off by default.
    "AI__Provider"                    = "AzureOpenAI"
    "AI__Endpoint"                    = var.ai_endpoint
    "AI__DeploymentName"              = var.ai_deployment_name
    "AI__MaxOutputTokens"             = tostring(var.ai_max_output_tokens)
    "AI__QuerySuggestMaxOutputTokens" = tostring(var.ai_query_suggest_max_output_tokens)
    "AI__ApiKey"                      = var.ai_api_key
    }, var.ai_api_key == "" || var.ai_embedding_deployment_name == "" ? {} : {
    # Document questions (RAG): the embedding deployment (text-embedding-3-large). Empty = the assistant has no document tool.
    "AI__EmbeddingDeploymentName" = var.ai_embedding_deployment_name
    }, var.enable_api_service_bus ? {
    # Activity logs go to the queue (send-only key); AccessLogFunction saves them. Switch on only after the
    # Function is deployed and tested.
    "ServiceBus__ConnectionString"   = azurerm_servicebus_queue_authorization_rule.api_send.primary_connection_string
    "ServiceBus__AccessLogQueueName" = azurerm_servicebus_queue.activity_log.name
  } : {})
}

# ---------------- Frontend (Angular SPA) ----------------

resource "azurerm_static_web_app" "web" {
  name                = "${var.name_prefix}-web"
  resource_group_name = azurerm_resource_group.rg.name
  location            = var.swa_location
  sku_tier            = "Free"
  sku_size            = "Free"
  tags                = var.tags

  # The GitHub Action link (repo/branch) is set by Azure when the workflow first deploys; do not let Terraform unlink it.
  lifecycle {
    ignore_changes = [repository_url, repository_branch]
  }
}

# Custom domain (e.g. www.propertymasterpro.com.de). Free on the Free SWA tier, with a free managed certificate.
# The DNS CNAME (custom_domain -> the SWA default hostname) must exist BEFORE `terraform apply`: Azure validates it
# during create. With Cloudflare DNS the record must be "DNS only" (grey cloud), or validation and the certificate fail.
resource "azurerm_static_web_app_custom_domain" "web" {
  count             = var.custom_domain == "" ? 0 : 1
  static_web_app_id = azurerm_static_web_app.web.id
  domain_name       = var.custom_domain
  validation_type   = "cname-delegation"
}

locals {
  frontend_url = var.custom_domain == "" ? "https://${azurerm_static_web_app.web.default_host_name}" : "https://${var.custom_domain}"
}

# ---------------- Cost guardrail ----------------

resource "azurerm_consumption_budget_resource_group" "budget" {
  name              = "budget-${var.name_prefix}"
  resource_group_id = azurerm_resource_group.rg.id
  amount            = var.budget_amount
  time_grain        = "Monthly"

  time_period {
    start_date = var.start_date
  }

  dynamic "notification" {
    for_each = [50, 80, 100]
    content {
      enabled        = true
      threshold      = notification.value
      operator       = "GreaterThanOrEqualTo"
      threshold_type = "Actual"
      contact_emails = var.budget_alert_emails
    }
  }
}

# Safety net for the whole subscription (catches anything created outside this Terraform).
# Alerts only; it does not stop spending.
resource "azurerm_consumption_budget_subscription" "budget" {
  name            = "budget-subscription-${var.name_prefix}"
  subscription_id = "/subscriptions/${var.subscription_id}"
  amount          = var.subscription_budget_amount
  time_grain      = "Monthly"

  time_period {
    start_date = var.start_date
  }

  dynamic "notification" {
    for_each = [50, 80, 100]
    content {
      enabled        = true
      threshold      = notification.value
      operator       = "GreaterThanOrEqualTo"
      threshold_type = "Actual"
      contact_emails = var.budget_alert_emails
    }
  }
}
