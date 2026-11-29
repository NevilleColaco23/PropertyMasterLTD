# ActivityLogFunction

Azure Function (.NET 8, isolated worker). It is triggered by each message on a Service Bus queue, reads the `UserActivityEvent` (defined in `Messaging.Shared`) and saves it to MongoDB. The API publishes those events from its activity-logging filter when Service Bus is configured.

## Local settings

`local.settings.json` holds connection strings, so it is **not committed** (it is listed in the root `.gitignore` and in this folder's `.gitignore`). Create it from the example:

```powershell
cd ActivityLogFunction
copy local.settings.example.json local.settings.json
```

Then replace every `<...>` placeholder in `local.settings.json`:

| Setting | What to put there |
|---|---|
| `AzureWebJobsStorage` | Storage used by the Functions host. `UseDevelopmentStorage=true` needs the Azurite emulator running. |
| `FUNCTIONS_WORKER_RUNTIME` | Leave as `dotnet-isolated`. |
| `MONGODB_URI` | MongoDB connection string. The database name is taken from the URI path (default `ListingDB`). |
| `ServiceBusConnection` | Connection string of the Service Bus namespace. The key needs the **Listen** right. |
| `ServiceBusQueueName` | Queue to listen on. It must be the queue the API publishes to (`ServiceBus:AccessLogQueueName` in the WebApi settings). |

### Alternative: user secrets

This function also reads .NET user secrets, so you can keep the MongoDB string out of the file:

```powershell
dotnet user-secrets set "MONGODB_URI" "<your MongoDB connection string>"
```

## Run

You need [Azure Functions Core Tools v4](https://learn.microsoft.com/azure/azure-functions/functions-run-local).

```powershell
func start
```

## Azure

In Azure, set the same names as **Application settings** on the Function App.

Never commit real values. If a connection string or key was ever committed, rotate it.
