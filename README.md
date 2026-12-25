# Property Master

A property and hotel management app for bookings, rooms and guests, built with Angular, .NET 10 and MongoDB.

[![CI](https://github.com/NevilleColaco23/PropertyMasterLTD/actions/workflows/ci.yml/badge.svg)](https://github.com/NevilleColaco23/PropertyMasterLTD/actions/workflows/ci.yml)
[![API deploy](https://github.com/NevilleColaco23/PropertyMasterLTD/actions/workflows/deploy-API.yml/badge.svg)](https://github.com/NevilleColaco23/PropertyMasterLTD/actions/workflows/deploy-API.yml)
[![Web deploy](https://github.com/NevilleColaco23/PropertyMasterLTD/actions/workflows/deploy-angular-frontend.yml/badge.svg)](https://github.com/NevilleColaco23/PropertyMasterLTD/actions/workflows/deploy-angular-frontend.yml)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Angular 21](https://img.shields.io/badge/Angular-21-DD0031?logo=angular)](https://angular.dev/)
[![MongoDB](https://img.shields.io/badge/MongoDB-Atlas-47A248?logo=mongodb)](https://www.mongodb.com/)
[![Azure Service Bus](https://img.shields.io/badge/Azure-Service%20Bus%20%2B%20Functions-0078D4?logo=microsoftazure)](https://azure.microsoft.com/)
[![Terraform](https://img.shields.io/badge/IaC-Terraform-7B42BC?logo=terraform)](terraform/README.md)
[![AI assistant](https://img.shields.io/badge/AI%20assistant-Azure%20OpenAI-0078D4?logo=openai&logoColor=white)](docs/assistant.md)

## Live demo

- App: [www.propertymasterpro.com.de](https://www.propertymasterpro.com.de) (use the guest login, no sign-up needed)
- API: [Swagger](https://propertymaster-api.azurewebsites.net/swagger)

It runs on free Azure plans, so the first request can be slow.

## Screenshots

![Dashboard with booking widgets](docs/screenshots/dashboard.png)

The dashboard shows booking trends, recent bookings and a calendar.

![Room planner with two bookings](docs/screenshots/room-planner.png)

The room planner shows which rooms are booked on each day.

![Bookings report](docs/screenshots/bookings.png)

The bookings report lists bookings for the property.

More: [login](docs/screenshots/login.png), [property selection](docs/screenshots/property-selection.png), [Swagger](docs/screenshots/swagger.png).

<!-- Still to add: team-feed.png, assistant.png -->

## Features

- Bookings with conflict detection, date changes, room moves, check-in and check-out
- Room planner, room blocks, guests, staff and reports
- Several properties, with access set per user
- Menu permissions per user (read or write), checked by the API on admin pages
- Dashboards with drag-and-drop widgets
- Activity log of who did what
- Email with retries
- Team feed with posts, comments and groups
- Sign-in with email, Google or a guest account
- Themes per user: the standard look or a transparent one, with a choice of background pictures or the user's own photo, and an optional Windows-style tiled dashboard ([details](docs/themes.md))
- AI booking assistant, off by default and enabled per user. It asks for confirmation before it creates or cancels a booking ([details](docs/assistant.md))

## Architecture

```mermaid
flowchart LR
    Web[Angular SPA] -->|REST, JWT| API[.NET API]
    API --> DB[(MongoDB)]
    API -->|activity events| Bus[Azure Service Bus]
    Bus --> Fn[Azure Function]
    Fn --> DB
    API -->|email outbox| Resend[Resend]
    API -->|assistant| AI[LLM provider]
```

The backend follows Clean Architecture. Controllers are thin and send commands and queries through MediatR. Each use case has its own handler, so it can be tested without HTTP. The assistant's tools reuse the same commands and queries, as the signed-in user.

Activity events go through Service Bus to an Azure Function. Without Service Bus, the API writes them to MongoDB itself. Emails are saved to an outbox in MongoDB first. A background service in the API sends them and retries failures.

## Tech stack

| Area | Technology |
|---|---|
| Frontend | Angular 21, Angular Material, angular-gridster2, Chart.js |
| Backend | .NET 10 (API, Azure Function, libraries and tests), C# 13 |
| Patterns | Clean Architecture, CQRS with MediatR |
| Data | MongoDB |
| Messaging | Azure Service Bus, Azure Functions |
| AI | Semantic Kernel with Azure OpenAI, Ollama or Gemini |
| Email | Resend |
| Tests | xUnit and Moq, Karma and Jasmine |
| Infrastructure | Azure, Terraform, GitHub Actions |

## Getting started

You need the .NET 10 SDK, Node 24 (the version CI uses) and MongoDB, local or Atlas.

**API**

```bash
cd WebApi
dotnet user-secrets set "ConnectionStrings:MongoDb" "<MongoDB connection string>"
dotnet user-secrets set "AuthenticationSettings:JwtSigningKeyBase64" "<base64 of 32+ random bytes>"
dotnet user-secrets set "GuestSettings:Password" "<a password you choose, 8+ characters>"
dotnet user-secrets set "TwoFactor:EncryptionKey" "<base64 of 32 random bytes>"   # optional: two-step login
dotnet run
```

The guest password is only used to create the demo guest account the first time. Without it, the guest login button answers "not configured". Nobody can sign in with it: the guest account only works through the button.

`TwoFactor:EncryptionKey` must be the same in every API that uses the same database. Without it two-step login can't be switched on. See [docs/two-step-login.md](docs/two-step-login.md).

The API starts on `http://localhost:5000`.

**Web app**

In a second terminal, from the repository root:

```bash
cd app
npm ci
npx ng serve
```

Open `http://localhost:4200`. The app already points to the API on `http://localhost:5000`. Use `npx ng serve` here: `npm start` serves over HTTPS, which does not match the HTTP API.

For demo data, see [scripts/README.md](scripts/README.md).

**Activity log function (optional)**

Copy `AccessLogFunction/local.settings.example.json` to `local.settings.json`, fill it in, and run `func start`. See its [README](AccessLogFunction/README.md).

**Settings**

As environment variables, use `__` between levels.

| Variable | Used for |
|---|---|
| `ConnectionStrings__MongoDb` | Database (required) |
| `AuthenticationSettings__JwtSigningKeyBase64` | Token signing (required) |
| `TwoFactor__EncryptionKey` | Two-step login: encrypts the authenticator keys |
| `AppSettings__MongoDbDatabaseName` | Database name, default `ListingDB` |
| `Resend__ApiKey`, `Email__From` | Sending email |
| `ExternalAuthenticationSettings__GoogleClientId` | Google sign-in |
| `ServiceBus__ConnectionString`, `ServiceBus__AccessLogQueueName` | Activity log queue |
| `AI__Provider`, `AI__Endpoint`, `AI__Model`, `AI__DeploymentName`, `AI__ApiKey` | Assistant |
| `FrontendSettings__BaseUrl` | Links in emails |
| `MONGODB_URI`, `ServiceBusConnection` | Azure Function only |

## Testing

```bash
dotnet test APIUnitProject.Tests    # backend
cd app && npm run test:ci           # frontend, needs Chrome
```

## Deployment

The API runs on Azure App Service and the web app on Azure Static Web Apps. Terraform creates both (see [below](#azure-setup-with-terraform)).

GitHub Actions runs the tests on pull requests and branch pushes. A change merged into `master` is tested again, then deployed. A release is tagged after the API or web app deploys. Setup is in [docs/ci-cd.md](docs/ci-cd.md).

## Azure setup with Terraform

Terraform is a tool that creates cloud resources from text files. Instead of clicking through the Azure portal, we describe what we need in the [`terraform/`](terraform/) folder, and Terraform builds it. Terraform sets up Azure; GitHub Actions then puts the code on it.

**What it creates**

| What | Why we need it | Plan |
|---|---|---|
| App Service | Runs the API | Free (F1) by default |
| Static Web App | Hosts the website, with an optional custom domain | Free |
| Service Bus queue | Holds activity log entries until they are saved | Basic, pay per use |
| Azure Function and its storage | Saves those entries to MongoDB | Pay per use, stops when idle |
| Application Insights | Keeps the Function's logs | Daily size limit |
| Budgets | Email a warning when costs grow | USD 5 a month for the app, USD 10 for the whole subscription |

The budgets only send emails. They do not stop spending.

**What it does not create:** the MongoDB Atlas database, the Azure OpenAI resource and the Resend account. Create these yourself and give Terraform their connection details.

**Set up a new Azure account**

You need [Terraform](https://developer.hashicorp.com/terraform/install) 1.5 or newer, the [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli) and an Azure subscription. In PowerShell:

```powershell
az login
cd terraform
copy terraform.tfvars.example terraform.tfvars    # then fill in your own values
.\bootstrap\create-state-storage.ps1 -SubscriptionId <subscription-id>    # only once
terraform init -backend-config="backend.hcl"
terraform plan -out tfplan     # shows what will change, changes nothing
terraform apply tfplan         # makes the changes
```

Always read the plan before you apply it. If it wants to change or delete something you did not expect, stop.

**Good to know**

- **Keep secrets out of Git.** `terraform.tfvars` holds your passwords and keys. Git ignores it, so never force it in.
- **Look after the state file.** Terraform uses it to remember what it created. It also contains secrets. The bootstrap script above makes a private place in Azure to store it.
- **The queue is off at first.** The API saves activity logs straight to MongoDB until you set `enable_api_service_bus = true`. Do that after the Function is deployed and tested.
- **Be careful with `terraform destroy`.** It deletes everything Terraform created. The MongoDB data is not touched.

The full guide is in [terraform/README.md](terraform/README.md). It covers the GitHub settings to add after the first run, and how to work with an existing setup.

## More docs

- [Activity logging](docs/activity-logging.md) and [email](docs/email.md)
- [Two-step login](docs/two-step-login.md)
- [AI assistant](docs/assistant.md)
- [Demo property](docs/demo-property.md) and [property selection](docs/property-selection.md)
- [Dashboard widgets](docs/dashboard-widgets.md) and [room planner](docs/room-planner.md)
- [Themes and backgrounds](docs/themes.md)

## Licence

[MIT](LICENSE). Copyright Property Master Dev Team.

## Contact

Property Master Dev Team. Questions and bugs: [GitHub issues](https://github.com/NevilleColaco23/PropertyMasterLTD/issues).
