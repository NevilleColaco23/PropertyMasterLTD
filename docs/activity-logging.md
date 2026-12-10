# Activity logging

What users do in the app is recorded in the MongoDB `UserActivityLogs` collection and shown in the dashboard's Activity Stream widget.

## What is logged

| Logged | Not logged |
|---|---|
| Creates, updates and deletes | Ordinary list and search-result reads |
| Logins (password, external provider, guest), sign-up, email confirmation | Detail views (property, guest, staff, menu permission) |
| Exports (`Bookings/ExportBookings`) | Dashboards, widget library, templates, room planner data |
| Guest ID document views (`GuestMaster/{guestId}/documents/{fileId}`) | Reports |
| Booking create, move, date change, cancel, and their failures (once each, see below) | |

Reads were logged once per page load and filled the log with noise, so the `LogList`/`LogView` attributes were taken off those endpoints. The attribute classes still exist, and records already stored are unchanged. Viewing a guest's ID document stays logged because it shows personal data. `ActivityLoggingScopeTests` fails if a list or view attribute is put back on a read endpoint.

## How an action is logged

Controller actions opt in with an attribute (`classfiles/Application/UserActivity/Attributes/ActivityLogAttribute.cs`):

```csharp
[LogExport("Bookings")]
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

## Where the entry goes: one writer

Every activity-log record is saved by `IActivityLogWriter` (`classfiles/Application/UserActivity/Services/IActivityLogWriter.cs`, implemented by `classfiles/Infrastructure/Services/ActivityLogWriter.cs`). `UserActivityService` (used by the filter) and `BookingActivityLogger` both write through it; nothing else writes to `UserActivityLogs`.

The writer:

- fills in what the caller left empty from the current request: IP address, user agent, session (or the request's trace id), the selected property from `X-Selected-Property` (also kept in the metadata as `selected_PropertyId`), and origin "Server";
- uses an `X-Activity-Message` header as the display message when the caller has none (origin "Client"); when the caller has its own message, the client's is kept in the metadata as `ClientDisplayMessage`;
- saves through `IUserActivityRepository`, so every record's id comes from the one `UserActivityLogs` counter;
- never throws. A record that can't be written is reported in the application log, and the action being logged still succeeds.

| `ServiceBus:ConnectionString` | Path |
|---|---|
| empty (production and local default) | Filter → `UserActivityService` → `IActivityLogWriter` → `UserActivityLogs`. |
| set | The filter publishes a `UserActivityEvent` (`Messaging.Shared`) to the `ServiceBus:AccessLogQueueName` queue (default `app-queue`). `AccessLogFunction` (Azure Function, .NET 10 isolated) saves it to `UserActivityLogs`. Booking records still go through the writer to MongoDB. |

Production has no Service Bus namespace (Terraform sets no connection string), so the writer path is what runs. To use the queue, see [AccessLogFunction/README.md](../AccessLogFunction/README.md).

### To do: move the Service Bus code into the writer

The Service Bus publish still lives in `ActivityLoggingActionFilter`; it is the one write path that does not go through `IActivityLogWriter`. Before Service Bus is used, that code must move into the writer, so that every record, booking records included, takes the same path. The `UserActivityEvent` must then carry **all** the fields a direct write saves. Today it has no:

- module, user agent, session id or duration
- success flag, error message or stack trace
- selected property (`PropertyId`) or origin

`AccessLogFunction` must save those fields too. Until then, turning Service Bus on would drop them from the filter's records.

## Booking actions

Booking create, room move, date change and cancellation are logged once each, from their command handlers, by `BookingActivityLogger` (`classfiles/Application/Bookings/Services/`). Their endpoints (`Bookings/CreateBooking`, `{id}/move-room`, `{id}/update-dates`, `{id}/cancel`) carry no activity-log attribute: they used to have one too, and every action was logged twice. The other booking changes (details, check-in, check-out, reprice, undo) have no handler logging and keep their `LogUpdate` attribute.

A booking record has:

- a booking-specific message, e.g. "jane moved booking K3X9… from Room 101 to Room 204", and metadata with `BookingId`, `OperationType` (`BookingCreate`, `BookingMove`, `BookingDateUpdate`, `BookingCancellation`) and the old/new values;
- entity type `Booking`, module `Bookings`, origin "Server", the handler's duration, and the booking's own property id;
- the IP address, user agent and session, added by the writer.

The user's name is looked up from the user id (falling back to "Unknown User"). A failed attempt writes one record with `IsSuccess = false`, the error and its stack trace. If writing the record fails, the booking action is not affected (`BookingActivityLoggingTests`).

Booking records don't have the filter's generic request metadata (`route_*`, `query_*`, `param_*`, `response_*`), and nothing measures the controller's own time on top of the handler's.

### Which booking, and what changed

Every booking record names the booking the way staff recognise it, by guest and room: "jane checked in booking K3X9… (John Smith, Room 101) in The Grand Meredian". It also carries two metadata keys:

- `Changes`: the changed fields, old → new, e.g. `Status: confirmed → checkedin; Price: (none) → 3000`. It is the same text the handler writes to the booking's own `log` field (`BookingChanges`), so the two never disagree.
- `EntityRef`: the booking id. `EntityId` is a number and a booking id is a string, so the id goes here instead; the My Activity Log widget uses it to open the booking.

For the actions the filter logs (details, check-in, check-out, reprice, undo check-in/out), the handler describes what it did on the request's `ActivityDetails` (scoped, `Application/UserActivity/Services`), through `BookingActivity.DescribeAsync` as soon as the booking is loaded, and sets `Changes` before saving. After the action has run, the filter reads it and uses it for the message, `Action`, `EntityType` and the two metadata keys. An action that describes nothing gets the generic message as before. `BookingActivityLogger` names the guest and adds the same keys for create, move, date change and cancel.

These endpoints also log failed attempts (`LogOnFailure = true`), like the four handler-logged actions do: one record with `IsSuccess = false`, a message such as "jane tried to check in booking K3X9… (John Smith, Room 101)", and `ErrorMessage` holding the reason the user was shown (the filter takes the `message` out of a `{ success, message }` response). A failed attempt has no `Changes`, since nothing was saved. The My Activity Log widget shows the reason under the row.

Records written before this change keep their old messages, for example "updated Bookings in in The Grand Meredian" (the doubled "in" is fixed for new records).

## Reading the log

| Endpoint | Returns |
|---|---|
| `GET /api/v1/activity/summary?recentCount=10` | The signed-in user's activity summary |
| `GET /api/v1/activity/widget?count=15` | The signed-in user's recent entries (at most 100): message, time, action, activity type, module and success. The **My Activity Log** dashboard widget (`activity-log`) asks for the latest 50. |

Both use only the signed-in user (from the token), never a user id from the request, and they don't return IP addresses. The guest login is one shared account, so guest visitors see each other's guest activity.

## Storage

- Collection `UserActivityLogs`. The ids come from the `UserActivityLogs` counter in `KeyCounter` (`EntityName: "UserActivityLogs"`). Until December 2026 `BookingActivityLogger` took its ids from a second counter (`_id: "UserActivityLog"`), so some booking records clashed with existing ids and were never saved; that counter document is no longer used.
- If the counter is ever behind the collection (records added by a script, a restored backup, an older build), the insert fails with a duplicate `_id`. `UserActivityRepositoryMongo` then raises the counter to the highest `_id` in use (`ICounterService.EnsureAtLeastAsync`, an atomic `$max`, so it never goes down) and tries again, up to 3 attempts. Existing records are never changed. `AccessLogFunction` uses the same repository, so it is covered too.
- Indexes, created by `UserActivityRepositoryMongo` on startup:
  - `Timestamp`
  - `UserId` + `Timestamp`
  - `EntityType` + `EntityId` + `Timestamp`
  - `ActivityType` + `Timestamp`
- Entries are never deleted automatically; there is no TTL index.

## Adding logging to a new endpoint

1. Put the matching attribute on the controller action, for example `[LogUpdate("Room")]`. Don't log plain reads (lists, detail views, dashboards, reports); log a read only when it exposes sensitive data, like the guest document view.
   If the handler logs the action itself, don't add an attribute as well, or it is logged twice. Code that logs outside the filter must write through `IActivityLogWriter` (or `UserActivityService`), never to the collection directly.
2. If the result's id property isn't `Id` or `{EntityType}Id`, set `EntityIdProperty`.
3. For a clearer message, send `X-Activity-Message` from the Angular service, or add a template to `ActivityMessageTemplates`.
4. To say which record was changed and how, take `ActivityDetails? activity = null` in the handler, call `activity.Describe(...)` once the record is loaded and set `activity.Changes` (see the booking handlers). The message and the widget pick it up with no other change.
