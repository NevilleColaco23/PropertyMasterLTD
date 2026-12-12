output "api_url" {
  value = "https://${azurerm_linux_web_app.api.default_hostname}"
}

output "api_app_name" {
  description = "Use as app-name in the deploy-API workflow."
  value       = azurerm_linux_web_app.api.name
}

output "frontend_url" {
  value = local.frontend_url
}

output "frontend_default_hostname" {
  description = "Target of the custom domain's CNAME record."
  value       = azurerm_static_web_app.web.default_host_name
}

output "static_web_app_api_token" {
  description = "Deployment token for the Angular workflow (GitHub secret). Run: terraform output -raw static_web_app_api_token"
  value       = azurerm_static_web_app.web.api_key
  sensitive   = true
}

output "function_app_name" {
  description = "The activity-log Function App (deploy target)."
  value       = azurerm_function_app_flex_consumption.activity_log.name
}

output "servicebus_namespace" {
  value = azurerm_servicebus_namespace.logs.name
}

output "activity_log_queue" {
  value = azurerm_servicebus_queue.activity_log.name
}

output "github_deploy_client_id" {
  description = "GitHub variable AZURE_FUNCTION_DEPLOY_CLIENT_ID (only when enable_github_oidc = true)."
  value       = var.enable_github_oidc ? azurerm_user_assigned_identity.github_deploy[0].client_id : null
}
