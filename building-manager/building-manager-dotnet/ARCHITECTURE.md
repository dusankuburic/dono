# Building Manager — .NET Architecture

**Technology Stack:** .NET 8 · ASP.NET Core · Microsoft Orleans 8 · Blazor WebAssembly + MudBlazor · PostgreSQL · Azure Blob Storage

This document describes the architecture as implemented in `building-manager-dotnet/`.

---

## System Overview

```
┌─────────────────────────────────────────────────────────────────────────┐
│                          BLAZOR WEBASSEMBLY                             │
│            src/BuildingManager.Blazor (MudBlazor 6.11 SPA)              │
│   Dashboard · Buildings · Residents · Keys · Work Orders · Finance      │
│   Reports · Deadlines · Providers · Assemblies · Announcements ·        │
│   Common Areas · Documents · Notifications · Credentials                │
└────────────────────────────────────┬────────────────────────────────────┘
                                     │ HTTPS / REST + Bearer JWT
                                     ▼
┌─────────────────────────────────────────────────────────────────────────┐
│                    ASP.NET CORE API + ORLEANS 8 SILO                    │
│                       src/BuildingManager.Api                           │
│                                                                         │
│   Controllers: Auth · Buildings · Assemblies · Deadlines ·              │
│                Documents · Notifications · Reports                      │
│   Authorization: JWT + Session Grain (fail-closed) ·                    │
│                  BuildingAccess · ManageOnly · ManagerRole              │
│   Reports: QuestPDF (assembly notice/minutes, fee status, SZ            │
│            registration application, semi-annual report) ·              │
│            ClosedXML (fee status Excel)                                 │
│   Outbound: ACS Email / SMS (dev-logging in Development, unconfigured   │
│             no-op otherwise) · opt-in NotificationEmailSender           │
│                                                                         │
│   ┌─────────────────────────────────────────────────────────────────┐   │
│   │                   CO-HOSTED ORLEANS 8 GRAINS                    │   │
│   │                                                                 │   │
│   │   IBuildingRegistryGrain ("global")                             │   │
│   │   IBuildingGrain         ("{buildingId}")                       │   │
│   │   IBuildingAccessGrain   ("{buildingId}")                       │   │
│   │   IFinanceGrain          ("{buildingId}|{yyyy-MM}")             │   │
│   │   IAssemblyRegistryGrain ("{buildingId}")                       │   │
│   │   IAssemblyGrain         ("{buildingId}|{assemblyId}")          │   │
│   │   IUserGrain             ("{email}")                            │   │
│   │   IUserSessionGrain      ("{sessionId}")                        │   │
│   │   INotificationGrain     ("{email}")                            │   │
│   │   ISchedulerGrain        ("global", 5-min Orleans Reminder)     │   │
│   └─────────────────────────────────────────────────────────────────┘   │
└───────────────┬─────────────────────────────────────────┬───────────────┘
                │ ADO.NET (Npgsql)                        │ Azure.Storage.Blobs
                ▼                                         ▼
┌───────────────────────────────┐         ┌───────────────────────────────┐
│          POSTGRESQL           │         │      AZURE BLOB STORAGE       │
│  Orleans membership, grain    │         │  Building documents (PDF /    │
│  storage ("buildingStorage"), │         │  images, 25 MB/file,          │
│  and reminders                │         │  1 GB/building; Azurite dev)  │
└───────────────────────────────┘         └───────────────────────────────┘
```

---

## Solution Projects

| Project | Role |
|---|---|
| `src/BuildingManager.Core` | Shared enums (`BuildingRole`, `UserRole`, `WorkOrderStatus`, `AssemblyStatus`, etc.), pure domain rules (`AssemblyRules`), UTC helpers (`UtcDateTime`), PBKDF2 password hashing. (Contains legacy unused `Entities/` from an earlier design.) |
| `src/BuildingManager.Infrastructure` | Azure Blob Storage implementation (`AzureBlobDocumentStorage`) behind `IBuildingDocumentStorage`. |
| `src/BuildingManager.Orleans.Interfaces` | Grain interfaces, `[GenerateSerializer]` records/DTOs, and `INotificationEmailSender`. |
| `src/BuildingManager.Orleans.Grains` | Grain implementations and persistent state classes (`State/BuildingGrainState.cs`, etc.). |
| `src/BuildingManager.Api` | Co-hosted ASP.NET Core REST API + Orleans 8 silo, authorization handlers, PDF/Excel report generators, notification dispatcher, ACS Email/SMS senders, health checks, OpenTelemetry/Serilog. |
| `src/BuildingManager.Blazor` | Blazor WebAssembly SPA with MudBlazor UI, JWT refresh handler (`AuthorizationMessageHandler`), per-building role service (`BuildingAccessService`), Blob file downloads. |
| `src/BuildingManager.Blazor.Mobile` | Unwired MAUI wrapper stub (not included in `BuildingManager.sln`). |
| `tests/BuildingManager.Tests` | xUnit tests covering domain rules, authorization policies/handlers, PDF/Excel reports, email opt-in, and in-process Orleans `TestCluster` integration tests (`ClusterFixture`). |

---

## Grain Model & State Partitioning

- **`IBuildingRegistryGrain` (`"global"`)**: index of initialized buildings for listing and scheduler sweeps.
- **`IBuildingGrain` (`"{buildingId}"`)**: aggregate state for a building's metadata, units (shares ≤ 100%, case-insensitive unique numbers), active and moved-out residents (co-owner shares ≤ 100%, emergency contacts), keys and checkout history, work orders (yearly sequence `WO-YYYY-NNNN`, notes, assignment, costs, 48h emergency deadlines), announcements, document metadata, legal deadlines, and fee structures.
- **`IFinanceGrain` (`"{buildingId}|{yyyy-MM}"`)**: monthly partitioned ledger storing payments received in that month, payments billed to that month, and expenses incurred in that month. `IBuildingGrain` fans out across `IFinanceGrain` instances to compute 12-month summaries and per-unit standings.
- **`IAssemblyRegistryGrain` (`"{buildingId}"`)** & **`IAssemblyGrain` (`"{buildingId}|{assemblyId}"`)**: per-assembly lifecycle (Scheduled → NoticeSent → InProgress → Completed / Cancelled), snapshotted voting shares on start, attendance, per-item voting against present votes, and repeated-session chaining.
- **`IUserGrain` (`"{email}"`)**: account credentials, account role, active session index, password reset tokens, and per-building membership roles (`Dictionary<string, BuildingRole>`).
- **`IBuildingAccessGrain` (`"{buildingId}"`)**: reverse index of member emails for a building (used for access listings, notifications, and scheduler passes).
- **`IUserSessionGrain` (`"{sessionId}"`)**: tracks access/refresh session validity and single-use rotating refresh token hashes; terminated on logout, password change, or password reset.
- **`INotificationGrain` (`"{email}"`)**: rolling inbox of up to 100 in-app notifications per user.
- **`ISchedulerGrain` (`"global"`)**: Orleans reminder firing every 5 minutes to publish due announcements, escalate emergency work orders (12h/24h/40h/48h), send assembly reminders (2d/1d/day-of), send legal deadline reminders (7d/3d/1d/overdue), alert on overdue keys (0h/24h/72h per checkout), and issue monthly payment reminders on/after the 16th.

---

## Authentication & Authorization

1. **JWT + Session Validation**: Access tokens carry `sub`, `email`, `name`, `role`, and `jti`. On every authenticated request `JwtBearerEvents.OnTokenValidated` verifies `IUserSessionGrain(jti).ValidateSessionAsync()` and **fails closed** on error so revoked sessions cannot slip through.
2. **Per-Building Roles**:
   - `ManagerRole` policy: account role `Manager`, `SubstituteManager`, `Admin`, or `CompanyAdmin` (gates creating new buildings).
   - `BuildingAccess` policy: `BuildingAccessHandler` checks building membership via `IUserGrain.GetBuildingRoleAsync(buildingId)` (admins bypass).
   - `ManageOnly` policy: `ManageBuildingHandler` checks `BuildingRole.Manager` or `BuildingRole.SubstituteManager` on the target building (admins bypass).
3. **Scoped `IBuildingAccess` Service**: caches per-request role and owned unit numbers (`Owner`/`CoOwner` resident records matching caller email) to enforce:
   - Finance endpoints restricted to managers and owners (tenants get 403 ProblemDetails).
   - `AllOwners` documents restricted to managers and owners (tenants get 403).
   - Resident PII (`Phone`, `SecondaryPhone`, `Email`, `EmergencyContact*`) scrubbed for non-managers except the caller's own record (owners may see other owners' primary phone/email).

---

## Deployment & Operations

- **Local Development**: `docker compose up -d` starts PostgreSQL (with automatic Orleans schema initialization via `infra/postgres/init/`) and Azurite for Blob Storage. Set `Orleans:UseInMemory=true` to run without PostgreSQL.
- **Azure IaC**: `infra/azure/main.bicep` provisions Container Apps (API + silo, capped at 1 replica until VNet peering for silo port 11111 is added), Container Registry, PostgreSQL Flexible Server, Storage Account, Key Vault (accessed via managed identity), Log Analytics + Application Insights, and Static Web Apps (Blazor client).
- **CI/CD**: `.github/workflows/building-manager-ci.yml` builds, tests, lints Bicep, and builds container images; `.github/workflows/building-manager-deploy.yml` deploys Bicep, builds/pushes the API image, applies Orleans SQL migrations (`sh infra/orleans-sql/apply.sh`), updates Container Apps, and deploys Static Web Apps.
