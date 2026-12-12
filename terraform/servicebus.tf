# ---------------- Activity logs: Service Bus queue ----------------
# The API sends each activity log to this queue; AccessLogFunction (function.tf) saves them to MongoDB in batches.
# Basic tier: queues only, billed per operation (no base fee). It has no duplicate detection, so duplicates are
# stopped in MongoDB instead (unique MessageId index, scripts/mongo/fixes/Create-ActivityLog-MessageId-Index.js).

resource "azurerm_servicebus_namespace" "logs" {
  name                = "sb-${var.name_prefix}-logs"
  resource_group_name = azurerm_resource_group.rg.name
  location            = var.function_location
  sku                 = "Basic"
  minimum_tls_version = "1.2"
  tags                = var.tags
}

resource "azurerm_servicebus_queue" "activity_log" {
  name         = var.activity_log_queue_name
  namespace_id = azurerm_servicebus_namespace.logs.id

  # A batch waits up to 2 minutes to fill (host.json maxBatchWaitTime, at most half the lock) and is then saved;
  # a message that wasn't saved comes back when its lock expires.
  lock_duration = "PT5M"
  # After 10 deliveries without being saved, Service Bus moves a message to the dead-letter queue.
  max_delivery_count = 10
  # Late logs are fine, lost logs are not: a message waits up to 14 days (e.g. Function or MongoDB down), then is
  # dead-lettered rather than dropped.
  default_message_ttl                  = "P14D"
  dead_lettering_on_message_expiration = true
  max_size_in_megabytes                = 1024
}

# Send-only key for the API. Listen/manage are not granted: the API can't read or delete messages.
resource "azurerm_servicebus_queue_authorization_rule" "api_send" {
  name     = "api-send"
  queue_id = azurerm_servicebus_queue.activity_log.id
  listen   = false
  send     = true
  manage   = false
}
