# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

Property Master: a property/hotel management system (bookings, rooms, guests, dashboards, social feed). The backend is .NET (Clean Architecture + CQRS via MediatR) on MongoDB, and the frontend is an Angular 21 standalone-component SPA (client-side only, no SSR). Activity logging goes through Azure Service Bus to Azure Functions (or straight to MongoDB without Service Bus), and email is sent from inside the API.

## Commands

Solution: `testAngularAPI.sln` (repo root).

```bash
# Backend API (netexi6.0). Local dev listens on http://localhost:5000 (both `dotnet run` and IIS Express); `dotnet run` honours $PORT
dotnet build WebApi/WebApi.csproj
dotnet run --project WebApi

# Tests (xUnit + Moq, net10.0). They reference WebApi/WebApi.csproj
dotnet test APIUnitProject.Tests
dotnet test APIUnitProject.Tests --filter "FullyQualifiedName~BookingsControllerTests"
dotnet test APIUnitProject.Tests --filter "FullyQualifiedName~BookingsControllerTests.GetBookings_ReturnsOkWithMediatorResult"

# Background services (net10.0).
# AccessLogFunction is an Azure Function; run it with `func start` from its folder
# (first copy local.settings.example.json to local.settings.json there; see its README)

# Frontend (run from app/)
npm install
npm start          # ng serve
npm run build      # ng build
npm test           # ng test (Karma/Jasmine)
```

The dev frontend calls `http://localhost:5000/api/v1` (`app/src/app/environments/environment.ts`).

## Repository layout gotchas

- **The API project is `WebApi/` at the repo root.** `classfiles/` holds the shared libraries (Domain, Application, Infrastructure, MongoDBBackend).
- `docs/` holds the feature docs (email, activity logging, demo property, widgets, CI/CD), `docs/design/` and `docs/notes/`. `scripts/mongo/{queries,seed,fixes,debug}/` and `scripts/*.mongodb.js` hold ad-hoc MongoDB shell scripts (everyday queries, seeding, data fixes, debugging). Neither is part of the build.
- C# namespaces use the `PropertyMaster.*` prefix (e.g. `PropertyMaster.Application.Bookings.Commands`). The assemblies keep their old names (`MyWarehouse.WebApi.dll` etc.), because `web.config`, `entrypoint.sh` and the deploy start them by name; the user-secrets id and the JWT issuer/audience (`MyWarehouse`) are also unchanged.

## Backend architecture

Project dependency chain (everything is in `classfiles/` except `WebApi/`, `Messaging.Shared/` and the workers, which are at the repo root):
`Domain` and `MongoDBBackend` (just `CounterService` and the `MongoStages` pipeline-stage constants) ← `Application` ← `Infrastructure` ← `WebApi`. `Messaging.Shared` (multi-target net6/net8) holds the Service Bus contracts, event models (`UserActivityEvent`, `EmailQueuedEvent`) and queue names, and every service shares it.

- **Controllers** (`WebApi/API/V1/*Controller.cs`) are thin. They inject `IMediator`, use the route `api/v{v:apiversion}/<Entity>` with `[ApiVersion("1.0")]`, and send commands/queries. Action names live in the route (e.g. `Bookings/GetBookings`, `Bookings/CreateBooking`).
- **Application** is organised by feature folder (`Bookings/Commands`, `Property`, `Posts`, `Groups`, `Dashboard`, `UserActivity`, …). Each command has a `XCommand` + `XCommandHandler` (+ `XRequest` DTO) next to it. Shared pieces (pipeline behaviors, mapping, repository interfaces under `Common/Dependencies/DataAccess`) live in `Application/Common`. Mongo collection names are constants in `Application/MongoCollections.cs`.
- **Infrastructure** registers everything via the `AddMy*` / `UseMy*` extension methods called from `WebApi/Startup.cs` (auth, Swagger, versioning, CORS, error handling, persistence, application dependencies). Configuration flows through the static `Config` wrapper (`Config.Init(configuration)`) plus `AddMyInfrastructureConfiguration` (Azure Key Vault, user secrets). MongoDB uses `IgnoreExtraElementsConvention` globally, and the database name comes from `AppSettings:MongoDbDatabaseName` (default `ListingDB`).
- **Activity logging**: controller actions carry attributes such as `[LogList("Bookings")]` / `[LogCreate(...)]` / `[ActivityLog(...)]` (`Application/UserActivity/Attributes`). `Infrastructure/Filters/ActivityLoggingActionFilter.cs` turns them into `UserActivityEvent`s. These go to Azure Service Bus (consumed by `AccessLogFunction`), or are written straight to MongoDB when Service Bus isn't configured (local dev). Human-readable messages are built by `ActivityDisplayMessageBuilder` / `ActivityMessageTemplates`.
- **Email**: `EmailQueueService` inserts a row into the MongoDB `EmailOutbox` collection and signals `WebApi/Email/EmailOutboxProcessor`, a background service in the API that sends through the Resend REST API with retries. There is no Service Bus step.
- **Database backup**: `DatabaseBackupController` (Admin Settings page) returns an encrypted backup of the whole database; the browser downloads it or uploads it to Google Drive. `DatabaseBackupTool` makes the key pair and decrypts. See `docs/database-backup.md`.
- The health check is at `/health`.
- **Tests** in `APIUnitProject.Tests` construct controllers or handlers directly with a mocked `IMediator`/repositories (`ControllersTest/`, `ApplicationTests/`, `DomainTests/`).

## Frontend architecture (`app/`)

- Standalone-component Angular 21 (no `standalone: false` components, no NgModules). There is no SSR: `npm run build` makes a client-only SPA in `dist/propertyMasterV3.0/browser` (deployed to Azure Static Web Apps). Uses Angular Material, angular-gridster2 for dashboard widgets, and chart.js/ng2-charts.
- Routing: `app.routes.ts` holds only the auth/landing entry routes (login, `propertySelector`, `create-user`, `activate`). **Every feature route must be nested as a child of `propertyLanding`** in `property/property-landing/property-landing.routes.ts`. That keeps the `PropertyLandingComponent` nav shell mounted and avoids menu re-fetching and flicker. Legacy top-level URLs redirect into `propertyLanding/...`.
- HTTP interceptors in `core/interceptors/`: `property-context.interceptor.ts` adds `X-Selected-Property` from `localStorage.selectedPropertyIds` to every request, and the others handle loading state and activity messages. Auth (JWT + Google) and guards live in `core/auth/`.
- Services build URLs from `environment.apiUrl`, which already includes `/api/v1` (e.g. `${environment.apiUrl}/Bookings`).
- The app shell menu is data-driven from MongoDB (`Menus` / `MenuPermissions` collections), so a new page usually also needs a menu document and permissions. The `scripts/mongo/seed/Add-*-MenuItem.js` scripts (for example `Add-GuestMaster-MenuItem.js`) are the pattern to follow.
- UI convention: social/feed features (`profile/`, team feed) should follow LinkedIn's visual style: card-based posts, distinct spacing, comment sections and stat rows, not flat continuous tiles.

## Deployment

All GitHub Actions workflows (`.github/workflows/`) trigger on pushes to **`master`** (production) and can also be run manually from the Actions tab. They used to trigger on a separate `Azure_web_App_Deployment` branch, which is retired. They deploy the API to Azure App Service (`dotnet publish WebApi -f net10.0`) and the Angular app to Azure Static Web Apps. The Azure infrastructure is defined in `terraform/` (see its README). Railway was used for hosting earlier and is no longer used; its config and guides were removed.

## Working rules

- After any backend change, run `dotnet build WebApi/WebApi.csproj`; after changing handlers or controllers, also run the relevant tests in `APIUnitProject.Tests`.
- After frontend changes, run `npm run build` from `app/`.
- Never push to `master` — it triggers production deployment. Ask first.
- Never put secrets, connection strings or API keys in code or appsettings files; they come from Azure Key Vault / user secrets.
- Keep changes small and focused on the task; don't refactor or rename unrelated code.
- New backend features follow the existing pattern: thin controller → MediatR command/query + handler in the matching `Application/<Feature>` folder → unit test.
- New pages need a route under `propertyLanding` plus a menu document and permissions (see Frontend architecture above).


