# Activity logging

What users do in the app is recorded in the MongoDB `UserActivityLogs` collection and shown in the dashboard's Activity Stream widget.

## How an action is logged

Controller actions opt in with an attribute (`classfiles/Application/UserActivity/Attributes/ActivityLogAttribute.cs`):

```csharp
[LogList("Bookings")]
[LogCreate("Property", Description = "Created new property")]
[ActivityLog(ActivityType.Export, "Bookings", "Exported bookings")]   // the general form
```

The shortcuts are `LogCreate`, `LogUpdate`, `LogDelete`, `LogView`, `LogList`, `LogExport` and `LogSearch`. Optional properties: `EntityIdProperty` (the property of the action's result that holds the entity id; default `Id` or `{EntityType}Id`), `Module`, `Description`, and `LogOnFailure` (by default only successful responses are logged).

`ActivityLoggingActionFilter` (`classfiles/Infrastructure/Filters/`) is a global MVC filter (`WebApi/API/ApiStartup.cs`). For an action with one of these attributes it:

1. runs the action and times it;
2. skips logging if the response failed, unless `LogOnFailure` is set;
3. collects:
   - the user: id from the `sub` claim, name from `unique_name`
   - the entity type and id, the action and the module
   - the IP address, user agent and duration
   - the selected property, from the `X-Selected-Property` header
   - request and response metadata
4. takes the display message from the `X-Activity-Message` header if the client sent one (origin "Client"). Otherwise it builds the message with `ActivityDisplayMessageBuilder` and `ActivityMessageTemplates` (origin "Server");
5. saves the entry, as described in the next section.

The Angular side: `property-context.interceptor.ts` adds `X-Selected-Property` to every request, and services that know better wording set `X-Activity-Message` (see `activity-message.service.ts`).

## Where the entry goes

| `ServiceBus:ConnectionString` | Path |
|---|---|
| empty (production and local default) | `UserActivityService.LogActivityAsync` writes straight to `UserActivityLogs`. |
| set | The filter publishes a `UserActivityEvent` (`Messaging.Shared`) to the `ServiceBus:AccessLogQueueName` queue (default `app-queue`). `AccessLogFunction` (Azure Function, .NET 10 isolated) saves it to `UserActivityLogs`. |

The Service Bus event carries fewer fields than a direct write: no module, user agent, session, duration, success flag or selected property.

Production has no Service Bus namespace (Terraform sets no connection string), so the direct write is what runs. To use the queue, see [AccessLogFunction/README.md](../AccessLogFunction/README.md).

## Booking actions

Booking create, room move, date change and cancellation are logged from their command handlers by `BookingActivityLogger` (`classfiles/Application/Bookings/Services/`), which writes to `UserActivityLogs` directly with booking-specific messages. The user's name is looked up from the user id. Failed attempts are logged too.

## Reading the log

| Endpoint | Returns |
|---|---|
| `GET /api/v1/activity/summary?recentCount=10` | The signed-in user's activity summary |
| `GET /api/v1/activity/widget?count=15` | The signed-in user's recent entries for the Activity Stream widget |

Both use only the signed-in user (from the token), never a user id from the request, and they don't return IP addresses. The guest login is one shared account, so guest visitors see each other's guest activity.

## Storage

- Collection `UserActivityLogs`. The ids come from the `UserActivityLogs` counter in `KeyCounter`.
- Indexes, created by `UserActivityRepositoryMongo` on startup:
  - `Timestamp`
  - `UserId` + `Timestamp`
  - `EntityType` + `EntityId` + `Timestamp`
  - `ActivityType` + `Timestamp`
- Entries are never deleted automatically; there is no TTL index.

## Adding logging to a new endpoint

1. Put the matching attribute on the controller action, for example `[LogUpdate("Room")]`.
2. If the result's id property isn't `Id` or `{EntityType}Id`, set `EntityIdProperty`.
3. For a clearer message, send `X-Activity-Message` from the Angular service, or add a template to `ActivityMessageTemplates`.
