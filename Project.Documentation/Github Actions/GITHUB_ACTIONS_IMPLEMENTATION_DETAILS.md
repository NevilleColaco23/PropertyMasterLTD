# 🚀 GitHub Actions CI/CD Pipeline Documentation

This document describes the GitHub Actions workflows in the **Property Master** repository. They test the code and deploy the backend API and the Angular frontend to Azure.

Production is deployed from the **`master`** branch. (An older, separate deployment branch is retired.) Never push to `master` without intending to deploy to production.

---

## 📌 Repository Overview & Architecture

| Service Component | Tech Stack | Hosting / Infrastructure | GitHub Workflow File |
| :--- | :--- | :--- | :--- |
| **Tests (CI)** | .NET 6/8 + Angular 21 | GitHub-hosted runners | `.github/workflows/ci.yml` |
| **Frontend UI** | Angular 21 | **Azure Static Web Apps** | `.github/workflows/deploy-angular-frontend.yml` |
| **Main Web API** | .NET 6 ASP.NET Core | **Azure App Service** (`propertymaster-api`) | `.github/workflows/deploy-API.yml` |

The Azure resources (App Service, Static Web App, app settings, budgets) are created by Terraform (see `terraform/`). The workflows only build and deploy code.

Email is sent from inside the API (Resend), so there is no separate worker deployment, and no workflow builds container images.

---

## 🛠️ Detailed Workflow Specifications

### 1. CI (`ci.yml`)
* **Triggers:** every pull request, every push to a branch other than `master`, and `workflow_call` (the two deploy workflows call it).
* **Inputs (when called):** `backend` and `frontend`, as the strings `'true'` or `'false'`, to choose which job runs.

#### Backend job (`windows-latest`)
1. Set up .NET 6 and 8.
2. `dotnet restore testAngularAPI.sln` and `dotnet build` in Release (`ShouldRunNpmInstall=false`, so the Angular `.esproj` does not run `npm install`).
3. `dotnet test APIUnitProject.Tests`; the `.trx` results are uploaded as the `backend-test-results` artifact.

#### Frontend job (`ubuntu-latest`)
1. Set up Node, `npm ci`, `npm run build`.
2. `npm run test:ci` (headless Chrome via `app/karma.ci.conf.js`).

> **TODO:** the frontend unit-test step is non-blocking (`continue-on-error`) because the Angular specs are out of date. It shows a warning on the run. Delete that line in `ci.yml` once the specs are repaired.

### 2. Main Web API (`deploy-API.yml`)
* **Triggers:** push to `master`, or manual (`workflow_dispatch`).
* **Jobs:** `test` (calls `ci.yml`, backend only) → `build` → `deploy`. Nothing is built or deployed unless the tests pass.
* **Target:** Azure App Service, app name taken from the `AZURE_WEBAPP_NAME` variable.

#### 🔐 Authentication Mechanism
Uses the App Service **publish profile**, stored as the repository secret `AZURE_WEBAPP_PUBLISH_PROFILE`.

#### ⚙️ Pipeline Steps
1. **Checkout** with full history (the version number is counted from git).
2. **Work out the version** with `scripts/stamp-version.mjs`.
3. **Setup .NET 6**, `dotnet build` and `dotnet publish -c Release -f net6.0`.
4. **Upload** the published output as an artifact.
5. **Deploy** it with `azure/webapps-deploy@v3`.

### 3. Angular Frontend (`deploy-angular-frontend.yml`)
* **Triggers:** push to `master`, pull requests into `master` (opened, synchronized, reopened, closed), and manual.
* **Jobs:** `test` (calls `ci.yml`, frontend only) → `build-and-deploy-frontend`; plus `close-pull-request`.
* **Target:** Azure Static Web Apps. Pull requests get a preview environment, which the close job removes when the PR is closed or merged.

#### 🔐 Authentication Mechanism
Uses the Static Web Apps deployment token stored as the secret `AZURE_STATIC_WEB_APPS_API_TOKEN`.

#### ⚙️ Pipeline Steps
1. **Checkout** with full history.
2. **Stamp version and change log** (`scripts/stamp-version.mjs`).
3. **Build and deploy** with `Azure/static-web-apps-deploy@v1` (`app_location: app`, output `dist/propertyMasterV3.0/browser`).

*Note: the deploy job only runs for `push` and `pull_request` events, so a manual run of this workflow does not deploy.*

---

## 📂 File System Location Rules

> ⚠️ **CRITICAL REQUIREMENT:**
> All workflow `.yml` files MUST reside in the repository root at:
> ```text
> PropertyMasterLTD/
>  └── .github/
>       └── workflows/
>            ├── ci.yml
>            ├── deploy-API.yml
>            └── deploy-angular-frontend.yml
> ```

### IDE Solution Explorer Mapping
To view workflow files inside Visual Studio project folders without altering their physical disk locations:
1. Right-click the project (e.g., `WebApi`) → **Add** → **Existing Item...**
2. Browse to `.github/workflows/` and select the `.yml` file.
3. Click the dropdown arrow on **Add** and select **Add As Link**.

---

## 🔒 Required GitHub Secrets & Variables

Both values come from Terraform outputs (see `terraform/README.md`).

| Name | Type | Used By |
| :--- | :--- | :--- |
| `AZURE_WEBAPP_NAME` | Variable (`terraform output -raw api_app_name`) | `deploy-API.yml` |
| `AZURE_WEBAPP_PUBLISH_PROFILE` | Secret (App Service publish profile) | `deploy-API.yml` |
| `AZURE_STATIC_WEB_APPS_API_TOKEN` | Secret (`terraform output -raw static_web_app_api_token`) | `deploy-angular-frontend.yml` |
| `GITHUB_TOKEN` | Automatic GitHub token | `deploy-angular-frontend.yml` (PR preview comments) |
