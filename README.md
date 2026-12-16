# Property Master

[![CI](https://github.com/NevilleColaco23/PropertyMasterLTD/actions/workflows/ci.yml/badge.svg)](https://github.com/NevilleColaco23/PropertyMasterLTD/actions/workflows/ci.yml)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Angular 21](https://img.shields.io/badge/Angular-21-DD0031?logo=angular)](https://angular.dev/)
[![MongoDB](https://img.shields.io/badge/MongoDB-Atlas-47A248?logo=mongodb)](https://www.mongodb.com/)
[![Azure Service Bus](https://img.shields.io/badge/Azure-Service%20Bus%20%2B%20Functions-0078D4?logo=microsoftazure)](https://azure.microsoft.com/)
[![Terraform](https://img.shields.io/badge/IaC-Terraform-7B42BC?logo=terraform)](terraform/README.md)

Property Master is a property and hotel management app I've been building and running on Azure. It covers the day-to-day side of running a few properties: bookings, a room planner, guests, rooms, dashboards you can rearrange, and a small team feed.

The frontend is Angular 21, the backend is a .NET 10 API (Clean Architecture with MediatR/CQRS), and the data lives in MongoDB Atlas. The Azure setup is in Terraform and gets deployed by GitHub Actions.

**Try it:** [www.propertymasterpro.com.de](https://www.propertymasterpro.com.de) — use the guest login to look around without signing up.
The API and its Swagger page are at [propertymaster-api.azurewebsites.net/swagger](https://propertymaster-api.azurewebsites.net/swagger).

Both are on free Azure tiers, so if nobody has used it for a while the first request can take a few seconds.

![Bookings report](docs/screenshots/bookings.png)

More screenshots: [login](docs/screenshots/login.png), [property selection](docs/screenshots/property-selection.png), [Swagger](docs/screenshots/swagger.png).

## What it does

- **Bookings** – create bookings, move them to another room, change dates, and see everything on a Gantt-style room planner.
- **Multiple properties** – a user can have access to several properties and switch between them. The selected one is sent with every API call in an `X-Selected-Property` header.
- **Dashboards** – drag-and-drop widgets (KPIs, charts, calendar, activity feed and so on). You can save layouts and pick a default.
- **Activity log** – actions are recorded per user and shown as readable messages, with a few analytics views on top.
- **Team feed** – posts, comments and groups.
- **Accounts** – sign-up with email activation, JWT login, Google sign-in and a guest/demo login.

## How it's put together

```
Angular 21 SPA (Azure Static Web Apps)
        │  HTTPS + JWT
        ▼
.NET 10 Web API (Azure App Service)
  Controllers → MediatR → Application → Domain
                              │
                        Infrastructure (auth, Mongo repositories)
        ▼
MongoDB Atlas
```

A few decisions worth knowing about:

- Controllers are kept thin. They just send a MediatR command or query, and the real work happens in handlers under `classfiles/Application`.
- Activity logging is driven by attributes on controller actions. If a Service Bus connection string is configured, the event goes to a queue and `AccessLogFunction` (an Azure Function) writes it to MongoDB. If not, the API writes it to MongoDB directly, which is how it runs locally and on the free tier right now.
- Emails go into a MongoDB outbox first, and a background service in the API sends them through Resend with retries. That way a sign-up email isn't lost if Resend has a bad moment. Details in [docs/email.md](docs/email.md).
- The menu and its permissions come from the database rather than being hard-coded in Angular.

## Repo layout

```
app/                 Angular frontend
WebApi/              ASP.NET Core API (controllers, email, Service Bus publisher)
classfiles/          Domain, Application, Infrastructure, MongoDBBackend
Messaging.Shared/    Message contracts shared by the API and the function
AccessLogFunction/   Azure Function: Service Bus queue → MongoDB
APIUnitProject.Tests/ Backend unit tests (xUnit + Moq)
terraform/           Azure infrastructure
scripts/             Version stamping and MongoDB seed/fix scripts
docs/                Guides and notes
```

## Running it locally

You'll need the .NET 10 SDK, Node 20.19+ and a MongoDB you can connect to (local or Atlas). You don't need Service Bus, RabbitMQ or Redis.

**1. Set your secrets.** Nothing secret goes in `appsettings*.json`, so use user secrets:

```bash
cd WebApi
dotnet user-secrets set "ConnectionStrings:MongoDb" "mongodb://localhost:27017/ListingDB"
dotnet user-secrets set "AuthenticationSettings:JwtSigningKeyBase64" "<base64 string, 32+ random bytes>"

# only if you want emails to actually send
dotnet user-secrets set "Resend:ApiKey" "<key>"
dotnet user-secrets set "Email:From" "noreply@your-domain.example"
```

The rest of the settings (Google client ID, CORS origins, guest login, Service Bus) are in `WebApi/appsettings.json` with safe defaults.

**2. Start the API.**

```bash
dotnet run --project WebApi
```

From the command line it runs on `http://localhost:5000`. From Visual Studio (IIS Express) it runs on `https://localhost:44346`, which is what the frontend expects out of the box. If you use the command line, change `apiUrl` in `app/src/app/environments/environment.ts`.

**3. Start the frontend.**

```bash
cd app
npm ci
npm start
```

Then open http://localhost:4200.

To seed a demo property and menus, see [scripts/README.md](scripts/README.md).

## Tests

```bash
dotnet test APIUnitProject.Tests      # backend

cd app && npm run test:ci              # frontend, headless Chrome
```

CI runs both on every pull request.

## Deployment

- **Infrastructure:** `terraform/` sets up the App Service, the Static Web App, the custom domain, budget alerts and the API's app settings. Terraform state is kept in Azure Storage. MongoDB Atlas is managed separately. See [terraform/README.md](terraform/README.md).
- **CI/CD:** `ci.yml` builds and tests every branch and PR. Pushing to `master` runs `deploy-API.yml` and `deploy-angular-frontend.yml`, which deploy to production, so changes go through a pull request. Secrets and variables are listed in [docs/ci-cd.md](docs/ci-cd.md).
- **Version:** worked out from git as `1.0.N`. You can see it on the login page and at `/api/v1/version`.

## GitHub Workflows

I use GitHub Actions to test and deploy this project. There are six workflows.

| Workflow | What it does | When it runs |
|---|---|---|
| **Test - Backend and Frontend** | Builds the code and runs the tests. | On every pull request, on pushes to other branches, and before a deploy. |
| **Deploy - Backend API** | Puts the .NET API live on Azure App Service, then checks that it is working. | When backend changes reach `master`, or when I run it myself. |
| **Deploy - Angular Website** | Puts the website live on Azure Static Web Apps. Pull requests to `master` get a preview site. | When frontend changes are pushed to `master` or opened in a pull request. |
| **Deploy - Activity Log Function** | Puts the Azure Function that saves activity logs live. | When its code changes reach `master`, or when I run it myself. |
| **Release - Tag Version After Deploy** | Creates a GitHub release with a version number like `v1.0.5`. | After the API or website is deployed successfully. |
| **Review - Claude on PR** | My invisible coding mate 😀  My friend Claude reviews the pull request and leaves comments. | Only when i or other contributors comment `@claude review`. |

### How it works

1. I make my changes on a branch and open a pull request.
2. The tests run automatically.
3. If I want a second opinion, I comment `@claude review`.
4. After I merge into `master`, the parts that changed are tested again and deployed.
5. When the API or website deploy succeeds, a new release is created.

All workflow files are in [`.github/workflows`](.github/workflows).

## More docs

| | |
|---|---|
| Activity logging | [docs/activity-logging.md](docs/activity-logging.md) |
| Email and account activation | [docs/email.md](docs/email.md) |
| Demo property and guest access | [docs/demo-property.md](docs/demo-property.md) |
| Property selection | [docs/property-selection.md](docs/property-selection.md) |
| Dashboards and widgets | [docs/dashboard-widgets.md](docs/dashboard-widgets.md), [docs/adding-widgets.md](docs/adding-widgets.md) |
| Room planner | [docs/room-planner.md](docs/room-planner.md) |
| Azure Function | [AccessLogFunction/README.md](AccessLogFunction/README.md) |
| Working with Claude Code in this repo | [CLAUDE.md](CLAUDE.md) |

If a doc and the code disagree, the code wins.

## What's next

- Clean up activity logging (stop logging plain page views, fix duplicate booking entries)
- Then turn on Azure Service Bus for activity logging in production
- File uploads with Azure Blob Storage
- Invoicing, later on

## License

Proprietary. All rights reserved. © Neville Colaco
