# 🏨 Property Master

[![CI](https://github.com/NevilleColaco23/PropertyMasterLTD/actions/workflows/ci.yml/badge.svg)](https://github.com/NevilleColaco23/PropertyMasterLTD/actions/workflows/ci.yml)
[![.NET 6](https://img.shields.io/badge/.NET-6.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Angular 21](https://img.shields.io/badge/Angular-21-DD0031?logo=angular)](https://angular.dev/)
[![MongoDB](https://img.shields.io/badge/MongoDB-Atlas-47A248?logo=mongodb)](https://www.mongodb.com/)
[![Azure Service Bus](https://img.shields.io/badge/Azure-Service%20Bus%20%2B%20Functions-0078D4?logo=microsoftazure)](https://azure.microsoft.com/)
[![Terraform](https://img.shields.io/badge/IaC-Terraform-7B42BC?logo=terraform)](terraform/README.md)

Property Master is a property and hotel management system: bookings and a room planner, properties and rooms, guests, configurable dashboards, an activity feed with analytics, and a team feed. It is an Angular 21 single-page app on a .NET 6 API built with Clean Architecture and CQRS, storing data in MongoDB. Activity logging is asynchronous through Azure Service Bus and Azure Functions, email goes out through Resend, and everything is hosted on Azure (App Service and Static Web Apps), provisioned with Terraform and deployed with GitHub Actions.

**Live**

- App: https://www.propertymasterpro.com.de (the original address, https://mango-hill-0174c7e10.4.azurestaticapps.net, still works)
- API: https://propertymaster-api.azurewebsites.net (Swagger at `/swagger`, health at `/health`, version at `/api/v1/version`)

> Both run on free Azure tiers, so the first request after a quiet period can take a few seconds while the API wakes up.

## Table of Contents

- [Overview](#overview)
- [Screenshots](#screenshots)
- [Architecture](#architecture)
- [Technology Stack](#technology-stack)
- [Project Structure](#project-structure)
- [Features](#features)
- [Getting Started](#getting-started)
- [Configuration](#configuration)
- [Email System](#email-system)
- [Deployment](#deployment)
- [API](#api)
- [Testing](#testing)
- [Documentation](#documentation)
- [Contributing](#contributing)
- [License](#license)
- [Author](#author)
- [Acknowledgments](#acknowledgments)
- [Support](#support)
- [Version History](#version-history)
- [Roadmap](#roadmap)

## Overview

- **Clean Architecture** with CQRS: thin controllers send MediatR commands and queries to handlers in the Application layer.
- **Angular 21** standalone-component SPA with Angular Material, draggable dashboard widgets (gridster) and Chart.js.
- **MongoDB** through a generic repository, unit of work and specification layer.
- **Authentication**: JWT, Google sign-in, an optional guest/demo login, and per-property access control.
- **Data-driven menus**: the navigation and its permissions come from MongoDB.
- **Activity logging**: attribute-driven, published to Azure Service Bus and stored by Azure Functions (or written straight to MongoDB when Service Bus is not configured).
- **Email**: a MongoDB outbox drained by a background service inside the API, delivered through Resend.
- **Real time**: a SignalR hub at `/chatHub`.
- **Infrastructure as code and CI/CD**: Terraform for Azure, GitHub Actions for tests and deployment. The running version is shown on the login page.

## Screenshots

### Login page
![Login page](docs/screenshots/login.png)

### Property selection
![Property selection](docs/screenshots/property-selection.png)

### Bookings report
![Bookings report](docs/screenshots/bookings.png)

*Captured from the live demo in guest mode.*

### Swagger API documentation
![Swagger UI](docs/screenshots/swagger.png)

## Architecture

```
 Angular 21 SPA  (Azure Static Web Apps)
        │   HTTPS + JWT, X-Selected-Property header
        ▼
 WebApi  (.NET 6, Azure App Service)
   Controllers ──► MediatR commands / queries
                     │
                     ├─ Application     handlers, validators, pipeline behaviors, mapping
                     ├─ Domain          entities and value objects
                     └─ Infrastructure  auth, Mongo repositories, activity filter, configuration
        ▼
 MongoDB  (Atlas)
```

The projects depend on each other in one direction: `Domain` ← `MongoDBBackend` ← `Application` ← `Infrastructure` ← `WebApi`. `Messaging.Shared` holds the event contracts and queue names used by the API and the functions.

### Activity logging and messaging

Controller actions carry attributes such as `[LogList]`, `[LogCreate]` and `[ActivityLog]`. `ActivityLoggingActionFilter` turns them into `UserActivityEvent` messages:

```
 Controller action
        │  ActivityLoggingActionFilter builds a UserActivityEvent
        │
        ├── Service Bus configured ──► queue "app-queue" ──► AccessLogFunction / ActivityLogFunction ──► MongoDB
        │
        └── not configured (local development, the current free-tier Azure setup) ──► written directly to MongoDB
```

RabbitMQ was the original broker. Its publisher code (`WebApi/Messaging Queue/RabbitMqPublisher.cs`) and a test endpoint are still in the repository but are not registered or used. See [RABBITMQ_TEMPORARILY_DISABLED.md](docs/history/RABBITMQ_TEMPORARILY_DISABLED.md). The old [messaging diagram](<Project.Documentation/Messaging Queue/Messaging Queue Architecture.png>) shows that retired design.

### Email

Email does not go through Service Bus. `EmailQueueService` writes a row to the MongoDB `EmailOutbox` collection and signals `EmailOutboxProcessor`, a background service inside the API, which sends it through the Resend REST API. See [Email System](#email-system). The `EmailWorker/` project is the older, separate worker for this job; it is no longer part of the deployed flow.

## Technology Stack

| Area | Technology |
|---|---|
| Backend | .NET 6 / ASP.NET Core 6 (WebApi, Application, Domain, Infrastructure). Tests, functions and the legacy worker use .NET 8; `Messaging.Shared` targets both. |
| Patterns | MediatR 10, AutoMapper 11, FluentValidation 11, generic repository / unit of work / specification |
| Data | MongoDB (MongoDB.Driver 2.19) on Atlas, `AspNetCore.Identity.MongoDbCore` for identity. Entity Framework Core 6 is still referenced by some older repositories; MongoDB is the data store. |
| Auth | JWT bearer, Google.Apis.Auth, optional Azure Key Vault configuration |
| Messaging | Azure Service Bus (`Azure.Messaging.ServiceBus` 7.18), Azure Functions (isolated worker, Service Bus trigger), `Messaging.Shared` contracts |
| Email | Resend REST API, called from a background service in the API |
| Logging | Serilog (console), optional Loggly sink |
| API docs | Swashbuckle (Swagger / OpenAPI), API versioning (`v1`) |
| Real time | SignalR (`ChatHub`) |
| Frontend | Angular 21, TypeScript 5.9, RxJS 7.8, Angular Material and CDK 21, angular-gridster2, Chart.js 4 with ng2-charts, FontAwesome 7. SSR files are scaffolded but not enabled. |
| Testing | xUnit and Moq (backend), Jasmine and Karma (frontend) |
| Infrastructure | Azure App Service (Linux, F1 by default), Azure Static Web Apps (Free), Terraform (`azurerm`), MongoDB Atlas |
| CI/CD | GitHub Actions |
| Other services | Resend (email), Cloudinary (image hosting) |

## Project Structure

```
.
├── app/                       Angular 21 SPA
│   ├── src/app/               core/ (auth, interceptors), property/ (landing shell and routes),
│   │                          dashboard/, bookings/, widgets/, profile/, shared/, services/, dialogs/
│   ├── public/staticwebapp.config.json   SPA fallback for Azure Static Web Apps
│   └── karma.ci.conf.js       Headless Chrome configuration used by CI
├── WebApi/                    ASP.NET Core 6 API
│   ├── API/V1/                Controllers (thin: send MediatR commands and queries)
│   ├── Email/                 Outbox processor and Resend sender
│   └── Messaging Queue/       Service Bus publisher (and the unused RabbitMQ publisher)
├── classfiles/                Shared libraries
│   ├── Domain/  Application/  Infrastructure/  MongoDBBackend/  SampleData/
├── Messaging.Shared/          Event models, queue names, publisher interfaces
├── AccessLogFunction/         Azure Function: Service Bus queue → MongoDB
├── ActivityLogFunction/       Azure Function: Service Bus queue → MongoDB
├── EmailWorker/               Older email worker (superseded by the in-API outbox processor)
├── APIUnitProject.Tests/      xUnit + Moq unit tests (net8.0)
├── terraform/                 Azure infrastructure
├── scripts/                   stamp-version.mjs and the MongoDB scripts (scripts/mongo/seed, fixes, debug)
├── Database/                  Data backups and booking scripts
├── docs/                      Guides, screenshots, and history/ (older implementation notes)
├── Project.Documentation/     Design notes, how-tos and diagrams
├── .github/workflows/         ci.yml, deploy-API.yml, deploy-angular-frontend.yml
├── CLAUDE.md                  Guidance for Claude Code
└── testAngularAPI.sln
```

C# namespaces still use the old `MyWarehouse.*` prefix.

## Features

**Bookings and rooms**
- Create bookings, move a booking to another room, and change its dates.
- Room planner (Gantt view) on the main dashboard, and a bookings report.
- Guest search and rooms per property.

**Properties and access**
- Several properties per user, with the selected property sent on every request (`X-Selected-Property`).
- Property and group administration screens (hidden from guest users).
- Data-driven menus with a menu-access mapping screen.

**Dashboards**
- Configurable dashboards with a widget library: KPI cards, charts, calendar, lists, activity feed and stream, analytics and a team feed.
- Save a dashboard as a new one, set a default, refresh and revert widgets.

**Activity and analytics**
- Per-user activity logging with human-readable messages.
- Analytics endpoints: summary, top users, distribution and more.

**Team feed**
- Posts, comments, acknowledgements, groups and feed settings (card-based, LinkedIn-style UI).

**Users and security**
- Sign-up with email activation, JWT login, Google sign-in and an optional guest login.
- Partner, product and transaction APIs.

**Platform**
- API versioning with Swagger, health and version endpoints, SignalR, structured logging and CORS configuration.

## Getting Started

### Prerequisites

- **.NET 6 SDK** and **.NET 8 SDK** (the API is .NET 6; the tests, functions and worker are .NET 8)
- **Node.js 20.19 or newer** (CI uses 24) with npm
- **MongoDB**: a local instance or a MongoDB Atlas cluster
- Optional: **Azure Functions Core Tools v4** and Azurite (to run the functions), **Docker**, **Terraform** and the **Azure CLI** (to manage the infrastructure)

RabbitMQ and Redis are not needed.

### 1. Clone

```bash
git clone https://github.com/NevilleColaco23/PropertyMasterLTD.git
cd PropertyMasterLTD
```

### 2. Configure the API

Secrets never go in `appsettings*.json`. Use .NET user secrets for local development:

```bash
cd WebApi
dotnet user-secrets set "ConnectionStrings:MongoDb" "mongodb://localhost:27017/ListingDB"
dotnet user-secrets set "AuthenticationSettings:JwtSigningKeyBase64" "<base64 secret, 32+ random bytes>"
# Optional, only needed to actually send email:
dotnet user-secrets set "Resend:ApiKey" "<your Resend API key>"
dotnet user-secrets set "Email:From" "noreply@your-domain.example"
```

Without a Service Bus connection string the API writes activity logs straight to MongoDB, so nothing else is required locally. See [Configuration](#configuration) for every setting.

### 3. Run the API

```bash
dotnet run --project WebApi
```

- From the command line the API listens on `http://localhost:5000` (set `PORT` to change it).
- From Visual Studio (IIS Express profile) it listens on `https://localhost:44346`, which is what the frontend expects by default.

### 4. Run the frontend

```bash
cd app
npm ci
npm start
# http://localhost:4200
```

The dev frontend calls `https://localhost:44346/api/v1` (`app/src/app/environments/environment.ts`). If you start the API from the command line instead, change `apiUrl` there to `http://localhost:5000/api/v1`.

### 5. Optional: the Azure Functions

`AccessLogFunction` and `ActivityLogFunction` need a real Service Bus namespace. Create `local.settings.json` from the example in each folder (see [AccessLogFunction/README.md](AccessLogFunction/README.md) and [ActivityLogFunction/README.md](ActivityLogFunction/README.md)), then run `func start`.

### Docker

`WebApi/Dockerfile` builds the API image. `WebApi/docker-compose.yml` is out of date: it still starts RabbitMQ and the removed `AccessLogWorker`, so it does not work as written.

## Configuration

Settings follow the .NET convention: nested keys use `:` in JSON and user secrets, and `__` in environment variables and Azure app settings (for example `ConnectionStrings__MongoDb`).

| Setting | Purpose |
|---|---|
| `ConnectionStrings:MongoDb` | MongoDB connection string |
| `AppSettings:MongoDbDatabaseName` | Database name (default `ListingDB`) |
| `AuthenticationSettings:JwtSigningKeyBase64` | JWT signing key (also `JwtIssuer`, `JwtAudience`, `TokenExpirationSeconds`) |
| `ExternalAuthenticationSettings:GoogleClientId` | Google sign-in client ID |
| `CorsSettings:AllowedOrigins` | Allowed browser origins. `appsettings.json` lists only localhost; Terraform adds the live Static Web App origin and, when `custom_domain` is set, the custom domain. |
| `FrontendSettings:BaseUrl` | Base URL used in activation-email links. Empty in the repo; set by Terraform in Azure and by `appsettings.Development.json` locally. |
| `GuestSettings:Username` / `Password` / `DemoPropertyId` | Guest login. The endpoint answers 503 until the username and password are set. |
| `Resend:ApiKey`, `Email:From` | Email delivery. Without an API key, queued emails are not sent. |
| `ServiceBus:ConnectionString`, `AccessLogQueueName`, `EmailQueueName` | Optional. When the connection string is empty, activity logs are written directly to MongoDB. |
| `SwaggerSettings:UseSwagger` | Turns Swagger on or off |
| `LogglySettings` | Optional Loggly logging (off by default) |

**Where values live**

- Local: .NET user secrets (see [Getting Started](#2-configure-the-api)).
- Azure: app settings on the App Service, managed by Terraform (`terraform/main.tf`).
- Committed files hold defaults and placeholders only. `appsettings.json` has non-secret defaults, and the tracked `appsettings.Development.json` / `appsettings.Production.json` must contain placeholders only (the rule is explained in `.gitignore`).
- Azure Key Vault is supported as an optional configuration source.

## Email System

Email uses a MongoDB outbox so a send is never lost if the provider is down.

1. A user action (for example sign-up) calls `EmailQueueService`, which inserts a row into the `EmailOutbox` collection and signals the processor.
2. `EmailOutboxProcessor` (a `BackgroundService` in the API) picks up due rows. It also polls every 30 seconds as a safety net.
3. `ResendHttpEmailSender` sends the message through the Resend REST API.
4. The row is marked `Sent`. A failed send is retried with exponential backoff (30 s, 60 s, 120 s, ...) up to 5 attempts, then marked `Failed`.

Outbox status values: `Pending` (0), `Queued` (1), `Processing` (2), `Sent` (3), `Failed` (4).

### Set up Resend

1. Create an account at [resend.com](https://resend.com) and an API key.
2. Add your sending domain under **Domains** and create the DNS records Resend gives you (DKIM and SPF, optionally DMARC) at your DNS provider.
3. Wait for propagation, then click **Verify** in Resend.
4. Set `Resend:ApiKey` and `Email:From` (a verified address) in user secrets locally, or in Terraform (`resend_api_key`, `email_from`) for Azure.

### Check the outbox

```javascript
// in mongosh
use ListingDB
db.EmailOutbox.find({ status: 4 })     // failed
db.EmailOutbox.aggregate([{ $group: { _id: "$status", count: { $sum: 1 } } }])
```

| Problem | Likely cause |
|---|---|
| Nothing is sent | `Resend:ApiKey` is not set (the API logs a warning) |
| "You can only send to your own email" | The sending domain is not verified in Resend |
| Rows stay `Failed` | Check `lastError` on the row and the API log stream |

More detail: [EMAIL_ACTIVATION_SYSTEM.md](<Project.Documentation/document files/EMAIL_ACTIVATION_SYSTEM.md>).

## Deployment

### Infrastructure (Terraform)

`terraform/` creates the resource group, an App Service plan with a Linux web app for the API, a free Static Web App for the frontend, and monthly budget alerts. It also sets the API's app settings, including the MongoDB connection string, JWT key, Resend key, `FrontendSettings__BaseUrl` and the CORS origins for the Static Web App. When `custom_domain` is set (e.g. `www.propertymasterpro.com.de`), it attaches that domain to the Static Web App, points `FrontendSettings__BaseUrl` (the links in emails) at it and adds it to CORS. MongoDB stays on Atlas and is not managed by Terraform. Terraform does not create Service Bus or the Functions. First-time setup is in [terraform/README.md](terraform/README.md).

Terraform state is stored remotely in a private Azure Storage blob (versioning and soft delete on, Azure AD sign-in, no access keys). The storage account is created once by `terraform/bootstrap/create-state-storage.ps1`, outside the Terraform configuration, and each machine points at it with a gitignored `terraform/backend.hcl` (template: `backend.hcl.example`) using `terraform init -backend-config=backend.hcl`. See [Remote state](terraform/README.md#remote-state), including how to migrate an existing local state.

### CI/CD (GitHub Actions)

| Workflow | Trigger | What it does |
|---|---|---|
| `ci.yml` | Pull requests and pushes to any branch except `master`; also called by the deploy workflows | Backend: restore, build (Release) and unit tests, with results uploaded. Frontend: `npm ci`, build and unit tests. |
| `deploy-API.yml` | Push to `master` | Runs the backend tests, then builds and deploys the API to Azure App Service. |
| `deploy-angular-frontend.yml` | Push to `master`; pull requests into `master` (preview) | Runs the frontend build and tests, then deploys to Azure Static Web Apps. |

Merging to `master` deploys to production, so work on a branch and open a pull request. Required GitHub secrets and variables are described in [GITHUB_ACTIONS_IMPLEMENTATION_DETAILS.md](<Project.Documentation/Github Actions/GITHUB_ACTIONS_IMPLEMENTATION_DETAILS.md>) and [terraform/README.md](terraform/README.md).

### Versioning

`scripts/stamp-version.mjs` computes a version from git (`1.0.N`). The login page shows the deployed Web and API versions, and the API reports its version at `/api/v1/version`.

### Azure Functions

The functions are not deployed by the current workflows. To run them in Azure, set the same names as in `local.settings.example.json` as Function App settings (see each function's README).

### Database backup

```bash
mongodump --uri="<connection string>" --out=./backup
mongorestore --uri="<connection string>" ./backup/ListingDB
```

## API

Base URL: `https://localhost:44346/api/v1` locally (or `http://localhost:5000/api/v1`), and `https://propertymaster-api.azurewebsites.net/api/v1` in Azure. Interactive documentation is at `/swagger`.

- Protected endpoints need `Authorization: Bearer <jwt>`.
- Most requests also carry `X-Selected-Property`, which the frontend adds automatically.
- Routes follow `api/v{version}/<Controller>`. Some include the action name, for example `Bookings/GetBookings` and `Bookings/CreateBooking`.

| Group | Route | What it covers |
|---|---|---|
| Account | `/account` | login, Google login, guest login, sign-up, email confirmation, resend activation |
| Property | `/property` | list, accessible properties, create, update, delete |
| Rooms | `/Rooms` | rooms for a property |
| Bookings | `/Bookings` | list, create, move room, update dates |
| Guests | `/Guests` | guest search and lookup |
| Dashboard | `/dashboard` | dashboards, widgets, defaults |
| Activity | `/Activity` | recent and per-user, type or entity activity |
| ActivityAnalytics | `/activity/analytics` | summary, top users, distribution and more |
| Posts, Groups, FeedSettings | `/posts`, `/groups`, `/feed-settings` | team feed |
| Menu, MenuPermissions | `/menu`, `/menupermissions` | data-driven navigation and permissions |
| Users | `/users` | user lists |
| Partner, Product, Transaction | `/partners`, `/products`, `/transactions` | business data |
| Messages | `/Messages` | snackbar messages |
| Health and version | `/health`, `/api/Health`, `/api/v1/version` | status |

The SignalR hub is at `/chatHub`. The full, current list (about 100 operations) is in Swagger.

## Testing

**Backend** (xUnit and Moq):

```bash
dotnet test APIUnitProject.Tests
dotnet test APIUnitProject.Tests --filter "FullyQualifiedName~BookingsControllerTests"
```

**Frontend** (Jasmine and Karma):

```bash
cd app
npm test            # watch mode
npm run test:ci     # one run in headless Chrome (what CI uses)
```

> **Known issue:** the Angular specs are out of date, so the frontend unit-test step in CI is non-blocking for now. The backend tests, the solution build and the frontend build do block.

CI (`.github/workflows/ci.yml`) runs all of this on every pull request.

## Documentation

| Topic | Where |
|---|---|
| Azure infrastructure and first-time setup | [terraform/README.md](terraform/README.md) |
| CI/CD workflows, secrets and variables | [GITHUB_ACTIONS_IMPLEMENTATION_DETAILS.md](<Project.Documentation/Github Actions/GITHUB_ACTIONS_IMPLEMENTATION_DETAILS.md>) |
| Azure Functions (local settings, running) | [AccessLogFunction](AccessLogFunction/README.md), [ActivityLogFunction](ActivityLogFunction/README.md) |
| Service Bus migration notes | [README_AzureServiceBus_Migration - 25Jul.md](<Project.Documentation/Managing user secret locally and azure/README_AzureServiceBus_Migration - 25Jul.md>) |
| Why RabbitMQ was disabled | [RABBITMQ_TEMPORARILY_DISABLED.md](docs/history/RABBITMQ_TEMPORARILY_DISABLED.md) |
| Email activation system | [EMAIL_ACTIVATION_SYSTEM.md](<Project.Documentation/document files/EMAIL_ACTIVATION_SYSTEM.md>) |
| Activity logging system | [ACTIVITY_LOGGING_SYSTEM_DOCUMENTATION.md](docs/history/ACTIVITY_LOGGING_SYSTEM_DOCUMENTATION.md) |
| Demo property and guest access | [DEMO_PROPERTY_SYSTEM.md](<Project.Documentation/document files/DEMO_PROPERTY_SYSTEM.md>) |
| Property selection and multi-property | [MULTIPLE_PROPERTY_SELECTION_IMPLEMENTATION.md](<Project.Documentation/document files/MULTIPLE_PROPERTY_SELECTION_IMPLEMENTATION.md>) |
| Dashboards and widgets | [ADD_NEW_WIDGETS_GUIDE.md](docs/history/ADD_NEW_WIDGETS_GUIDE.md), [ADDING_NEW_DASHBOARDS_GUIDE.md](docs/history/ADDING_NEW_DASHBOARDS_GUIDE.md), [DASHBOARD_WIDGETS_STATUS.md](docs/DASHBOARD_WIDGETS_STATUS.md) |
| Room planner | [ROOM_PLANNER_IMPLEMENTATION.md](docs/history/ROOM_PLANNER_IMPLEMENTATION.md) |
| MongoDB scripts (seed, fixes, debug) | [scripts/README.md](scripts/README.md) |
| Older implementation notes | [docs/history/](docs/history/) |
| Working in this repository with Claude Code | [CLAUDE.md](CLAUDE.md) |

The notes under `docs/history/` describe how features were built at the time. Where they disagree with this README, trust this README and the code.

## Contributing

1. Create a branch from `master`: `git checkout -b feature/your-change`.
2. Make a small, focused change, and add or update tests.
3. Open a pull request into `master`. CI must pass before you merge.
4. Merging to `master` deploys to production, so never push to `master` directly.

**Commit messages**: a short subject line, then a body that explains what was wrong and why the change fixes it.

**Coding standards**
- C#: Microsoft conventions, `async`/`await`, dependency injection. Follow the existing pattern for new features: thin controller, MediatR command or query with a handler in the matching `Application/<Feature>` folder, and a unit test.
- TypeScript / Angular: the Angular style guide, standalone components, and every new page nested under `propertyLanding` in `property-landing.routes.ts` (plus a menu document and permissions, see `scripts/mongo/seed/`).
- Never commit secrets, connection strings or API keys.

## License

This project is proprietary and confidential. All rights reserved.

## Author

**Neville Colaco**

- GitHub: [@NevilleColaco23](https://github.com/NevilleColaco23)
- Repository: [PropertyMasterLTD](https://github.com/NevilleColaco23/PropertyMasterLTD)

## Acknowledgments

- Microsoft (.NET, ASP.NET Core, Azure) and the Angular team
- MediatR, AutoMapper, FluentValidation and Serilog
- MongoDB, Terraform and GitHub Actions
- Resend for email delivery and Cloudinary for image hosting

## Support

- Issues: https://github.com/NevilleColaco23/PropertyMasterLTD/issues
- Pull requests: https://github.com/NevilleColaco23/PropertyMasterLTD/pulls

## Version History

The deployed version is automatic (`1.0.N`, shown on the login page). The notes below describe the major generations of the product.

### Version 4.0 (current)
- Clean Architecture rewrite with CQRS
- MongoDB as the primary database
- Angular 21 frontend
- Azure Service Bus and Azure Functions for asynchronous activity logging (replacing RabbitMQ)
- Email through a MongoDB outbox processed inside the API, delivered by Resend
- Azure App Service and Static Web Apps, provisioned with Terraform and deployed with GitHub Actions

### Version 3.0
- Angular Material integration, improved UI and enhanced authentication

### Version 2.0
- First Angular frontend, basic CRUD and JWT authentication

### Version 1.0
- Initial .NET Web API with basic property management

## Roadmap

- [ ] Repair the Angular unit specs and make them blocking in CI
- [ ] Fix or remove the out-of-date `WebApi/docker-compose.yml`
- [ ] Azure Blob Storage for file uploads
- [ ] Advanced search
- [ ] Payment gateway integration
- [ ] Multi-tenant support
- [ ] Mobile app
- [ ] Push notifications
- [ ] Chat attachments
- [ ] Calendar integration
- [ ] Document management
- [ ] Audit trail visualization

---

**Last updated:** November 2026
**Status:** Active development
**Maintainer:** Neville Colaco
