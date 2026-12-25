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
   - the client's IP address (`ClientIpAddress`: the last `X-Forwarded-For` entry, which Azure adds), user agent and duration
   - the selected property, from the `X-Selected-Property` header
   - request and response metadata, except values whose name contains "token" or "password" (such as the token of an email confirmation link)
4. builds the display message with `ActivityDisplayMessageBuilder` and `ActivityMessageTemplates` (origin "Server"). Text sent by the client never becomes the display message;
5. saves the entry, as described in the next section.

The Angular side: `property-context.interceptor.ts` adds `X-Selected-Property` to every request, and services can send their own wording in `X-Activity-Message`, which is kept as metadata only (see `activity-message.service.ts`).

## Where the entry goes: one writer

Every activity-log record is saved by `IActivityLogWriter` (`classfiles/Application/UserActivity/Services/IActivityLogWriter.cs`, implemented by `classfiles/Infrastructure/Services/ActivityLogWriter.cs`). `UserActivityService` (used by the filter) and `BookingActivityLogger` both write through it; nothing else writes to `UserActivityLogs`.

The writer:

- fills in what the caller left empty from the current request: IP address, user agent, session (or the request's trace id), the selected property from `X-Selected-Property` (also kept in the metadata as `selected_PropertyId`), and origin "Server";
- keeps an `X-Activity-Message` header in the metadata as `ClientDisplayMessage`, at most 200 characters. It is never the display message. Older records may still have origin "Client", from when it could be;
- gives the record a unique `MessageId` (a GUID);
- sends it to Service Bus when that is configured, otherwise saves it through `IUserActivityRepository` (every record's id comes from the one `UserActivityLogs` counter), as described below;
- records which of those paths the record took in its `Source` field (`Direct`, `DirectFallback` or `ServiceBus`; see Storage);
- never throws. A record that can't be written is reported in the application log, and the action being logged still succeeds.

| `ServiceBus:ConnectionString` | Path |
|---|---|
| empty (local default; production until Service Bus is switched on) | Writer → `IUserActivityRepository` → `UserActivityLogs`. |
| set | Writer → Service Bus queue `ServiceBus:AccessLogQueueName` (`activity-log`) → `AccessLogFunction` → `UserActivityLogs`, a batch at a time. |

The filter has no Service Bus code of its own: every record, booking records included, takes the writer's path.

### The Service Bus path

**Sending (API).** `ActivityLogWriter` maps the record to a `UserActivityEvent` (`Messaging.Shared`) with `ActivityLogMessage.ToEvent` (`classfiles/Infrastructure/ActivityLogging/`). The event carries every field a direct write saves: user, activity type, entity, action, display message, time, IP address, user agent, session, success flag, error message, stack trace, duration, module, property id, origin and the metadata (nested values such as `Changes` keep their structure). The only field it doesn't carry is the id, which the Function takes from the counter. `ServiceBusPublisher` (`WebApi/Messaging Queue/`, registered once in `Startup.cs`) sends it as JSON, with the record's `MessageId` as the Service Bus MessageId. It never logs message bodies.

**Fallback.** If the send fails or takes longer than `ServiceBus:SendTimeoutSeconds` (default 3 s), the writer saves the record straight to MongoDB instead, with the same `MessageId`, and logs a warning. A log is never lost because Service Bus is down, and the request is never failed by it. If a timed-out send did in fact arrive, the Function's copy is rejected by the `MessageId` index, so it is still one record.

**Saving (AccessLogFunction).** The Function (`AccessLogFunction/`, .NET 10 isolated, Flex Consumption) is triggered with batches: up to 500 messages, waiting up to 2 minutes for at least 100 (`host.json`). Late logs are fine. `ActivityLogBatchProcessor` handles a batch:

| Message | What happens |
|---|---|
| Valid | Saved with one unordered `InsertMany` for the whole batch (`ActivityLogBatchStoreMongo`; ids reserved from the counter in one step), then completed. |
| Already saved (same `MessageId`: a retried batch, a redelivered message, or the API's fallback) | The unique index rejects it; it counts as done and is completed. Nothing is stored twice. |
| The same `MessageId` twice in one batch | Saved once; both completed. |
| Invalid (not JSON, unknown activity type, no action, no timestamp, no MessageId) | Dead-lettered at once with reason `InvalidActivityLog` and a description (never the body). |
| Not saved because of a MongoDB error (partial failure, or MongoDB unreachable) | Left unsettled: its lock (5 minutes) expires and it is delivered again. After 10 deliveries (`max_delivery_count`) Service Bus moves it to the dead-letter queue. Records of the same batch that were saved are completed. |
| Its `_id` was taken (counter behind the collection) | The counter is raised past the highest id and the record retried, up to 3 attempts, as in the repository. |

Messages that wait 14 days without being saved are dead-lettered too (`dead_lettering_on_message_expiration`), not dropped. Dead-lettered messages stay in the queue's `$deadletterqueue` subqueue: inspect them with Service Bus Explorer in the Azure portal and resubmit them once the cause is fixed.

**Queue name.** One setting, `ServiceBus:AccessLogQueueName` (app setting `ServiceBus__AccessLogQueueName`), is read by both the API and the Function's trigger. Its default is `ServiceBusQueueNames.AccessLog` (`activity-log`).

**Azure.** The namespace (Basic tier), queue, Function App and its storage and Application Insights are in `terraform/servicebus.tf` and `terraform/function.tf`; the deployment workflow is `.github/workflows/deploy-function.yml`. The API gets the (send-only) connection string only when the Terraform variable `enable_api_service_bus` is true, which is switched on after the Function is deployed and tested. Rollout steps: [terraform/README.md](../terraform/README.md#activity-logs-service-bus-and-the-function). Running the Function locally: [AccessLogFunction/README.md](../AccessLogFunction/README.md).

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

### Access Report (system admins)

**Admin Reports > Access Report** (`/propertyLanding/access-report`) shows everyone's entries for system admins: time, user, activity, property, outcome, device and IP, with filters (period, user, property, module, type, outcome, text search), totals, paging and a CSV export of up to 2,000 rows. Stack traces and session ids are not shown.

| Endpoint | Returns |
|---|---|
| `GET /api/v1/AccessReport?from=&to=&userId=&propertyId=&module=&activityType=&outcome=&search=&page=1&pageSize=50` | One page, newest first (page size 10–200), and totals over everything the filters match. The period defaults to the last 7 days. |
| `GET /api/v1/AccessReport/options` | The filter choices: users, properties, modules, activity types. |

Both return 403 to anyone who is not a system admin (`SystemAdmins` collection) and to the guest demo, and the menu is hidden from them (`SystemAdminMenus`). Reading the report is not logged. Code: `classfiles/Application/AccessReport/AccessReport.cs`, `WebApi/API/V1/AccessReportController.cs`, `app/src/app/core/Settings/AccessReport/`. To set up the menu, run `scripts/mongo/seed/Add-AccessReport-MenuItem.js`: it points an existing "Access Report" menu at the screen or creates one.

### User Access Report (system admins)

Not part of the activity log, but its companion: **Admin Reports > User Access Report** (`/propertyLanding/user-access-report`, `GET /api/v1/UserAccessReport`) shows what every user can do on every menu, in two views that keep users as rows so it works for any number of users: **By user** (one row per user, 25 per page) and **By screen** (one row per menu, listing its users). The levels are **Can edit** (`write`), **View only** (`read`), **Hidden**, or no access. The level follows the same rules the app uses to build a user's menu: a `MenuPermissions` row that is active and within its `From` and `To` dates (`MenuPermissionRule`; the dates are not applied to system admins), not `hidden`, on a menu that is not switched off, and for system-admin-only screens a system admin. With several rows for one menu the strongest active one counts. When a permission exists but one of those rules blocks it, the cell is shown struck through with the reason. A menu's dropdown screens follow its permission. Same admin check as above. Code: `classfiles/Application/UserAccessReport/UserAccessReport.cs`, `WebApi/API/V1/UserAccessReportController.cs`, `app/src/app/core/Settings/UserAccessReport/`. Menu: `scripts/mongo/seed/Add-UserAccessReport-MenuItem.js`.

## Storage

- Collection `UserActivityLogs`. The ids come from the `UserActivityLogs` counter in `KeyCounter` (`EntityName: "UserActivityLogs"`). Until December 2026 `BookingActivityLogger` took its ids from a second counter (`_id: "UserActivityLog"`), so some booking records clashed with existing ids and were never saved; that counter document is no longer used.
- If the counter is ever behind the collection (records added by a script, a restored backup, an older build), the insert fails with a duplicate `_id`. `UserActivityRepositoryMongo` then raises the counter to the highest `_id` in use (`ICounterService.EnsureAtLeastAsync`, an atomic `$max`, so it never goes down) and tries again, up to 3 attempts. Existing records are never changed. `AccessLogFunction`'s bulk insert (`ActivityLogBatchStoreMongo`) does the same for the records of a batch whose id was taken.
- `Source`: how the record reached the database, set by the code that writes it (never by the caller), so it says what really happened. Records from before December 2026 have none.

  | `Source` | Meaning | Set by |
  |---|---|---|
  | `Direct` | Service Bus isn't configured (local dev, or `enable_api_service_bus = false`): the API wrote it to MongoDB | `ActivityLogWriter` |
  | `DirectFallback` | Service Bus is configured, but the send failed or timed out, so the API wrote it to MongoDB instead | `ActivityLogWriter` |
  | `ServiceBus` | Sent to the queue and saved by `AccessLogFunction` | `ActivityLogMessage` (Function side) |

  It doesn't travel in the Service Bus message; the Function sets it when it saves the record. If `DirectFallback` records show up while Service Bus is on, sends are failing or slow: look for "Could not send activity log" warnings in the API log. A send that timed out but did arrive keeps the `DirectFallback` copy (the Function's is rejected by the `MessageId` index).
- `MessageId`: every record written since December 2026 has one (older records don't). The unique, partial index `ux_MessageId` on it is what makes the Service Bus path safe against duplicates. Neither the API nor the Function creates it: run `scripts/mongo/fixes/Create-ActivityLog-MessageId-Index.js` once, before switching the API to Service Bus. The Function logs an error at startup if it is missing.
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
3. For a clearer message, add a template to `ActivityMessageTemplates`, or describe the action as in step 4.
4. To say which record was changed and how, take `ActivityDetails? activity = null` in the handler, call `activity.Describe(...)` once the record is loaded and set `activity.Changes` (see the booking handlers). The message and the widget pick it up with no other change.
