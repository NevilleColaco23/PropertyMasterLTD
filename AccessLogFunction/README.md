# AccessLogFunction

Azure Function (.NET 10, isolated worker, Flex Consumption). It reads activity logs from the Service Bus queue in **batches** (up to 500 messages, waiting up to 2 minutes for at least 100; see `host.json`) and saves each batch to MongoDB's `UserActivityLogs` with one bulk insert. The API's `ActivityLogWriter` sends the logs when Service Bus is configured.

The logic is in `classfiles/Infrastructure/ActivityLogging/ActivityLogBatchProcessor.cs` (unit tested in `APIUnitProject.Tests`); `Functions/AccessLogServiceBusFunction.cs` only settles the messages:

- saved, or already saved (same `MessageId`): completed;
- invalid: dead-lettered with reason `InvalidActivityLog`;
- not saved because of a MongoDB error: left alone, so the lock expires and it comes back; after 10 deliveries Service Bus dead-letters it.

Duplicates are prevented by the unique `ux_MessageId` index (Service Bus Basic has no duplicate detection). The Function never creates that index: run `scripts/mongo/fixes/Create-ActivityLog-MessageId-Index.js` once. At startup the Function logs an error if the index is missing. Message bodies are never logged. Full description: [docs/activity-logging.md](../docs/activity-logging.md).

## Settings

| Setting | Local (`local.settings.json`) | Azure (set by Terraform, `terraform/function.tf`) |
|---|---|---|
| `AzureWebJobsStorage` | `UseDevelopmentStorage=true` (needs the Azurite emulator) | `AzureWebJobsStorage__accountName`, managed identity |
| `FUNCTIONS_WORKER_RUNTIME` | `dotnet-isolated` | set by the platform |
| `ServiceBusConnection` | A connection string with the **Listen** right | `ServiceBusConnection__fullyQualifiedNamespace`, managed identity (role Azure Service Bus Data Receiver on the queue) |
| `ServiceBus__AccessLogQueueName` | `activity-log` | `activity-log`. The same setting the API sends to. |
| `MONGODB_URI` | MongoDB connection string | from `terraform.tfvars` (`function_mongodb_connection_string`, or the API's) |
| `AppSettings__MongoDbDatabaseName` | `ListingDB` | `ListingDB`. The same setting the API uses; the database in the URI path is ignored. |
| Application Insights | none needed | `APPLICATIONINSIGHTS_CONNECTION_STRING`, capped at 0.1 GB/day |

## Run locally

`local.settings.json` holds connection strings, so it is **not committed** (it is listed in the root `.gitignore`). Create it from the example and replace every `<...>` placeholder:

```powershell
cd AccessLogFunction
copy local.settings.example.json local.settings.json
```

If you have an older `local.settings.json`, rename its `AccessLogQueueName` key to `ServiceBus__AccessLogQueueName` and add `AppSettings__MongoDbDatabaseName`.

You need [Azure Functions Core Tools v4](https://learn.microsoft.com/azure/azure-functions/functions-run-local) and Azurite:

```powershell
func start
```

## Deploy

`.github/workflows/deploy-function.yml` deploys on pushes to `master` that change the Function or the shared code, once its OIDC identity and GitHub variables are set up (see the workflow's header). To deploy by hand:

```powershell
dotnet publish AccessLogFunction -c Release -o publish
cd publish; Compress-Archive * ../function.zip -Force; cd ..
az functionapp deployment source config-zip -g rg-propertymaster -n propertymaster-activitylog --src function.zip
```
