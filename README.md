# Qatra

A platform for monitoring water outages across city neighborhoods and analyzing them with AI. Citizens report from a Flutter app with a single tap and a short text in their local dialect. The system groups reports into incidents, ranks neighborhoods by priority, predicts the water-arrival cycle, and displays the results on an operator dashboard.

> **Engineering principle:** the model understands and writes; the code computes and decides.

---

## Table of Contents

- [Overview](#overview)
- [Architecture](#architecture)
- [Tech Stack](#tech-stack)
- [Repository Structure](#repository-structure)
- [Running Locally](#running-locally)
- [Configuration](#configuration)
- [Database and Migrations](#database-and-migrations)
- [API Reference](#api-reference)
- [Project Status](#project-status)
- [Team Structure and Git Workflow](#team-structure-and-git-workflow)
- [Developers](#developers)

---

## Overview

| Problem | Qatra's solution |
|---|---|
| No digital data on how regularly water reaches neighborhoods or when it is cut off | Citizen reports are collected and analyzed in real time |
| Scattered reports are hard to rely on | Reports are merged into "incidents" and unique devices are counted to raise confidence |
| The utility doesn't know which neighborhood most needs intervention | Neighborhoods are ranked with a transparent, explainable priority formula |
| It is unclear whether a delay is normal or caused by a fault | A prediction engine detects abnormal delays |

### Three "brains" working together

| Component | Role |
|---|---|
| **Language model (LLM)** | Understands the citizen's text (extraction) and writes the two justification sentences for the manager |
| **Prediction service** (Python FastAPI) | Estimates the water cycle and detects abnormal delays (`abnormalDelay`) |
| **Deterministic code (C#)** | Merging, device counting, the priority formula, and the daily limit |

Sensitive decisions (priority and merging) stay in deterministic code to guarantee transparency and fairness and to prevent model hallucinations.

---

## Architecture

```
 Flutter app ──► ASP.NET Core API ──► SQL Server (MonsterASP.NET)
                       │
                       ├──► Language model   (extraction + justification)
                       └──► Prediction service (FastAPI on Render)
```

### Report flow

1. **Ingestion:** the API validates the device (hash of its key), saves the report as `Pending`, and responds immediately without waiting for the AI.
2. **Background processing:** a worker extracts data with the language model, validates it, merges the report into an incident, then generates the justification.
3. **Dashboard:** priority is computed on demand (it is not stored, because the recency factor changes every hour) and the prediction is attached to it.
4. **Expiration:** an expiration worker closes idle incidents, and the dashboard endpoints are protected.

---

## Tech Stack

- **Backend:** ASP.NET Core Web API (.NET 10), Entity Framework Core
- **Database:** SQL Server (hosted on MonsterASP.NET)
- **Mobile app:** Flutter
- **Prediction service:** Python FastAPI (hosted on Render)
- **Language model:** via API (extraction and justification)

---

## Repository Structure

```
qatra-api/
├── README.md
└── Qatra.Api/
    ├── Controllers/     Entry points (ReportsController, NeighborhoodsController, ...)
    ├── DTOs/            Request and response models
    ├── Data/            AppDbContext and DbSeeder
    ├── Helpers/         Utilities (IssueTypeMapper)
    ├── Interfaces/      Service interfaces (the contract between the two sections)
    ├── Models/          Database entities
    │   └── Enums/       IssueType, IncidentStatus, ProcessingStatus
    ├── Options/         Configuration classes (IOptions)
    ├── Services/        Business logic
    ├── Migrations/      Run by one person only (see below)
    ├── Program.cs
    └── appsettings.json
```

---

## Running Locally

### Prerequisites

- .NET SDK 10
- Visual Studio 2022+ or VS Code
- Access to the hosted database (port 1433)

### Steps

**1. Clone the repository**
```bash
git clone https://github.com/<USERNAME>/qatra-api.git
cd qatra-api
```

**2. Configure the database connection string (User Secrets)**

In Visual Studio: right-click the `Qatra.Api` project → **Manage User Secrets**, and put this in `secrets.json`:

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "The connection string is sent to each member privately"
  }
}
```

Or from the terminal (inside the `Qatra.Api` folder):
```bash
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "connection-string-here"
```

> ⚠️ **Never push the connection string or any API key to GitHub, and never put them in `appsettings.json`.**
> The `UserSecretsId` is already present in the project file.

**3. Run the project**
```bash
cd Qatra.Api
dotnet run
```
Then open: `http://localhost:5136/swagger`

On first run, `DbSeeder` automatically seeds the ten neighborhoods if the neighborhoods table is empty.

**If the project cannot connect to the database**, test access to the server from PowerShell:
```powershell
Test-NetConnection server-address -Port 1433
```

---

## Configuration

| Section | Key | Description | Where to set it |
|---|---|---|---|
| `ConnectionStrings` | `DefaultConnection` | SQL Server connection | **User Secrets** |
| `Reporting` | `DailyReportLimit` | Maximum reports per device per day | `appsettings.json` |
| `MlService` | `BaseUrl` | Prediction service URL (without `/predict`) | `appsettings.json` |
| `MlService` | `TimeoutSeconds` | Request timeout (free hosting sleeps, so a long timeout is needed) | `appsettings.json` |
| `AiExtraction` | `ApiKey` | Language model key | **User Secrets** |
| `AiExtraction` | `Model` | Model name | `appsettings.json` |

On the hosting platform, secret values are passed as environment variables in the form `AiExtraction__ApiKey` and `ConnectionStrings__DefaultConnection`.

---

## Database and Migrations

### Tables

| Table | Purpose |
|---|---|
| `Neighborhoods` | Neighborhoods: name, coordinates, population, and prior cycle (`PriorCycleDays`, `PriorCycleSd`) |
| `Devices` | Anonymous devices (only the key hash is stored) |
| `Reports` | Individual reports |
| `Incidents` | Incidents that group similar reports |
| `WaterSupplyEvents` | Water-arrival events (the source of intervals for prediction) |
| `Predictions` | Log of predictions, to compare against reality later |

### Important rule

> **Only one person runs Migrations against the hosted database.**
> Do not run `Update-Database` or `dotnet ef database update`. If you need to change `Models` or `AppDbContext`, tell the database owner so they can create a single unified Migration and push it with the code.

---

## API Reference

### Citizen app

| Request | Description |
|---|---|
| `GET /api/neighborhoods` | List of neighborhoods (for the dropdown and the map) |
| `POST /api/reports` | Submit a new report |
| `POST /api/reports/{id}/followup` | Follow-up question: outage duration |

**Example: submitting a report**
```http
POST /api/reports
Content-Type: application/json

{
  "deviceKey": "device-key-from-flutter",
  "neighborhoodId": 1,
  "text": "ما جانا ماء من ثلاث ايام",
  "quickButton": "outage"
}
```

| Response | Meaning |
|---|---|
| `201` with `{ id, needsFollowup }` | Saved with `Pending` status |
| `400` | Invalid quick button |
| `404` | Neighborhood not found |
| `429` | Device exceeded its daily limit |

Allowed values for `quickButton`: `outage` and `contaminated`.

**Follow-up question:** if `needsFollowup = true`, the app asks the citizen "How many days?" and then sends:
```http
POST /api/reports/{id}/followup
{ "deviceKey": "same device key", "durationDays": 3 }
```
Returns `204` on success, and `403` if the device does not own the report.

### Predictions, dashboard, and development

| Request | Description |
|---|---|
| `GET /api/predictions/{neighborhoodId}` | Cycle prediction and abnormal-delay detection |
| `POST /api/dev/extract` | Language extraction testing (development environment only) |
| `GET /api/incidents` | Incidents ranked by priority (for the dashboard) |
| `GET /api/incidents/{id}` | Incident details |
| `PATCH /api/incidents/{id}/status` | Change an incident's status (in progress / resolved) |

---

## Project Status

**The project is complete.** All steps below have been implemented and merged.

| Step | Scope | Status |
|---|---|---|
| — | Models, Enums, `AppDbContext`, Migrations, `DbSeeder` | ✅ Done |
| 1 | Report ingestion (`ReportsController` + `ReportIngestionService`) | ✅ Done |
| 2 | Prediction (`PredictionService` + `PredictionsController`) | ✅ Done |
| 3 | Language extraction (`AiExtractionService`) | ✅ Done |
| 4 | Merging into incidents (`IncidentMergingService`) | ✅ Done |
| 5 | Processing worker (`ReportProcessingWorker`) | ✅ Done |
| 6 | Ranking and early warning (`RankingAndWarningService` + `IncidentsController`) | ✅ Done |
| 7 | Automatic justification (`AiExplanationService`) | ✅ Done |
| 8 | Idle-incident expiration (`IncidentExpirationWorker`) + dashboard protection | ✅ Done |

---

## Team Structure and Git Workflow

### Division of work

| | Section A: AI and processing | Section B: Business logic and dashboard |
|---|---|---|
| **Steps** | 2, 3, 5, and 7 | 4, 6, and 8 |
| **Nature** | Model calls, validation, and background orchestration | Database queries, deterministic formulas, and dashboard endpoints |

The two sections communicate through **agreed interfaces** in the `Interfaces/` folder (such as `IIncidentMergingService` and `IRankingAndWarningService`), so each section can work in parallel without waiting for the other.

### Git rules

1. One branch per step: `feature/<step-name>`, and no direct work on `main`.
2. Before starting: `git pull origin main`.
3. A small Pull Request per step, reviewed before merging.
4. After a PR is merged, the other member pulls `main` immediately.
5. In `Program.cs`, each section has its own registration area separated by a comment.
6. Secrets (connection strings and keys) are never pushed.

```bash
git checkout main
git pull origin main
git checkout -b feature/step-name
# ... work ...
git add .
git commit -m "feat: short description"
git push -u origin feature/step-name
```

---

## Developers

- **[Shaikhah Masjedi](https://github.com/ShaikhahMasjedi/)**
- **[Mariam Abdulrahman](https://github.com/MariamAbdulrahman/)**
