# Property Master

[![CI](https://github.com/NevilleColaco23/PropertyMasterLTD/actions/workflows/ci.yml/badge.svg)](https://github.com/NevilleColaco23/PropertyMasterLTD/actions/workflows/ci.yml)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Angular 21](https://img.shields.io/badge/Angular-21-DD0031?logo=angular)](https://angular.dev/)
[![MongoDB](https://img.shields.io/badge/MongoDB-Atlas-47A248?logo=mongodb)](https://www.mongodb.com/)
[![Azure Service Bus](https://img.shields.io/badge/Azure-Service%20Bus%20%2B%20Functions-0078D4?logo=microsoftazure)](https://azure.microsoft.com/)
[![Terraform](https://img.shields.io/badge/IaC-Terraform-7B42BC?logo=terraform)](terraform/README.md)
[![AI assistant](https://img.shields.io/badge/AI%20assistant-Azure%20OpenAI-0078D4?logo=openai&logoColor=white)](#ai-booking-assistant)

Property Master is an app for managing properties and hotels. I built it, and I run it on Azure.

You can use it to handle bookings, rooms and guests, build your own dashboard, and post updates to your team.

**Try it:** [www.propertymasterpro.com.de](https://www.propertymasterpro.com.de). Use the guest login, no sign-up needed.

**API docs:** [Swagger page](https://propertymaster-api.azurewebsites.net/swagger)

It runs on free Azure plans, so the first page can take a few seconds to load.

![Bookings report](docs/screenshots/bookings.png)

More screenshots: [login](docs/screenshots/login.png), [property selection](docs/screenshots/property-selection.png), [Swagger](docs/screenshots/swagger.png).

## What it does

- **Bookings:** create them, change dates, move rooms, and see them all on a room planner.
- **Multiple properties:** switch between the properties you have access to.
- **Dashboards:** drag and drop widgets, then save your layout.
- **Activity log:** see who did what.
- **Team feed:** posts, comments and groups.
- **Accounts:** email sign-up, Google sign-in or guest login.
- **AI booking assistant:** a chat that checks room availability and prepares bookings. It is not open to everyone, see [below](#ai-booking-assistant).

## AI booking assistant

I added a chat assistant that can find properties, check which rooms are free for a stay, list bookings, look up guests, and prepare a booking or a cancellation. It never changes anything on its own: it shows a summary first, and the booking is only created or cancelled after I answer yes in a later message.

It is not open to the public. Access is switched on per user, on request, and the demo guest only sees the demo property.

I built it as a Semantic Kernel agent. Its tools call the same MediatR queries and commands the API already uses, as the signed-in user, so it can only see what that user can see. It runs on Azure OpenAI (a gpt-5-mini deployment). The provider can be switched to Ollama or Gemini with the `AI` settings.

<!-- TODO: add docs/assistant-demo.gif -->

Safety and cost controls:

- It is off by default. An admin master switch turns it on, and a second switch covers the demo guest.
- Each user is enabled one by one, with an optional end date and an optional daily message limit (20 a day unless set).
- The demo guest shares 5 messages a day across all visitors.
- The counters are in MongoDB, so they survive restarts and are shared by every API instance.
- Creating or cancelling a booking needs an explicit confirmation, and the model cannot confirm for the user.
- The API key is not in the repo. Locally it is a user secret. In Azure it is an App Setting, set through Terraform from an environment variable. Terraform only references the Azure OpenAI resource, it does not manage it.

One limit: I have only tried it with gpt-5-mini. The Ollama and Gemini paths are written, but I have not run tool calls against them. Details are in [docs/assistant.md](docs/assistant.md).

## Built with

- **Frontend:** Angular 21
- **Backend:** .NET 10 API (Clean Architecture, CQRS with MediatR)
- **Database:** MongoDB Atlas
- **Hosting:** Azure, set up with Terraform
- **Deployment:** GitHub Actions

## How it works

```
Angular website  ->  .NET API  ->  MongoDB
```

- The controllers only pass requests on. The real work is in `classfiles/Application`.
- Activity logs go to an Azure Service Bus queue, and an Azure Function saves them. Without Service Bus, the API saves them itself. That is how it runs today.
- Emails are saved to the database first, then sent through Resend. If sending fails, it tries again.
- The menu and its permissions come from the database.
- The AI assistant is a Semantic Kernel agent inside the API. Its tools call the existing MediatR queries and commands.

## Folders

```
app/                    Angular website
WebApi/                 .NET API
classfiles/             Shared backend code
Messaging.Shared/       Messages shared by the API and the function
AccessLogFunction/      Azure Function for activity logs
APIUnitProject.Tests/   Backend tests
terraform/              Azure setup
scripts/                Database and version scripts
docs/                   Guides and notes
```

## Run it on your computer

You need the .NET 10 SDK, Node 20.19 or newer, and MongoDB (local or Atlas).

**1. Add your secrets**

```bash
cd WebApi
dotnet user-secrets set "ConnectionStrings:MongoDb" "mongodb://localhost:27017/ListingDB"
dotnet user-secrets set "AuthenticationSettings:JwtSigningKeyBase64" "<base64 string, 32+ random bytes>"

# only needed to send real emails
dotnet user-secrets set "Resend:ApiKey" "<key>"
dotnet user-secrets set "Email:From" "noreply@your-domain.example"
cd ..
```

**2. Start the API**

```bash
dotnet run --project WebApi
```

This starts it on `http://localhost:5000`. The website expects `https://localhost:44346` (the Visual Studio default), so if you use the command line, change `apiUrl` in `app/src/app/environments/environment.ts`.

**3. Start the website**

```bash
cd app
npm ci
npm start
```

Open http://localhost:4200. To add demo data, see [scripts/README.md](scripts/README.md).

## Tests

```bash
dotnet test APIUnitProject.Tests      # backend
cd app && npm run test:ci             # frontend
```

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

### From code to live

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
| AI booking assistant | [docs/assistant.md](docs/assistant.md) |
| Deployment secrets and settings | [docs/ci-cd.md](docs/ci-cd.md) |
| Azure setup | [terraform/README.md](terraform/README.md) |
| Azure Function | [AccessLogFunction/README.md](AccessLogFunction/README.md) |
| Working with Claude Code in this repo | [CLAUDE.md](CLAUDE.md) |

If a doc and the code say different things, trust the code.

## What's next

- Tidy up the activity log
- Turn on Service Bus in production
- Add file uploads
- Add invoicing later

## License

Proprietary. All rights reserved. © Neville Colaco
