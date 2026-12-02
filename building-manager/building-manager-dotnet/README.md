# Building Manager - .NET Application

Mobile-first digital platform for building managers.

## Tech Stack

| Component | Technology |
|-----------|------------|
| Backend | .NET 8 ASP.NET Core API hosting an Orleans 8 silo (virtual actors) |
| UI | Blazor WebAssembly + MudBlazor |
| Database | PostgreSQL (Orleans clustering, grain state and reminders) |
| Storage | Azure Blob Storage (documents; Azurite locally) |
| Hosting | Azure Container Apps (API), Static Web Apps (client) |
| Telemetry | OpenTelemetry → Application Insights |

## Project Structure

```
src/
├── BuildingManager.Core/              # Enums, rules (AssemblyRules), password hashing
├── BuildingManager.Infrastructure/    # Blob document storage
├── BuildingManager.Orleans.Interfaces/# Grain interfaces and DTOs
├── BuildingManager.Orleans.Grains/    # Grain implementations
├── BuildingManager.Api/               # REST API + Orleans silo (the deployable)
├── BuildingManager.Blazor/            # Blazor WebAssembly client
└── BuildingManager.Blazor.Mobile/     # MAUI wrapper (stub, not in the solution)

infra/
├── orleans-sql/                       # Orleans PostgreSQL schema + apply.sh
├── postgres/init/                     # Docker init: database + schema on first start
└── azure/main.bicep                   # Azure resources

tests/
└── BuildingManager.Tests/             # Grain tests on an in-process cluster
```

## Quick Start

```bash
# Start PostgreSQL and Azurite. On first start the Orleans schema is applied
# automatically. Ports are configurable if taken, e.g.
# POSTGRES_PORT=55432 docker compose up -d (then point ConnectionStrings__OrleansStorage at it).
docker compose up -d

# Secrets are not in appsettings. Give the API a JWT secret (>= 32 chars)
# and, for the seeded admin account, credentials, via user secrets:
dotnet user-secrets set "Jwt:Secret" "dev-only-secret-at-least-32-characters!" --project src/BuildingManager.Api
dotnet user-secrets set "Auth:AdminEmail" "admin@example.com" --project src/BuildingManager.Api
dotnet user-secrets set "Auth:AdminPassword" "a-strong-password" --project src/BuildingManager.Api
# ... or environment variables: Jwt__Secret / Auth__AdminEmail / Auth__AdminPassword.

# Run the API on http://localhost:5000 (launch profile: Development, local
# connection strings). The API is also the Orleans silo; no separate host.
dotnet run --project src/BuildingManager.Api

# No database at hand? Run with in-memory Orleans storage (data is lost on exit):
Orleans__UseInMemory=true dotnet run --project src/BuildingManager.Api

# Run the Blazor WebAssembly client (needs a static file server, e.g. VS/VS Code
# launch or `dotnet tool install -g dotnet-serve` then `dotnet serve` on the
# publish output). Serve it on http://localhost:5002 or :7071, the origins the
# API allows in Development (Cors:AllowedOrigins in appsettings.Development.json).
# The client reads the API address from src/BuildingManager.Blazor/wwwroot/appsettings.json
# (ApiBaseUrl, default http://localhost:5000).
```

Everything in containers (API on :5000, client on :5002): put `JWT_SECRET`
(at least 32 characters; compose fails fast if unset) and optionally
`ADMIN_EMAIL` / `ADMIN_PASSWORD` in a `.env` file next to `docker-compose.yml`
(ignored by git), then:

```bash
docker compose --profile app up -d --build
```

Compose names containers after the project (no fixed `container_name`). If an
older `buildingmanager-postgres`/`-redis`/`-azurite` container from a previous
compose file still holds a port, remove it. A Postgres volume created before
the schema was applied automatically has no Orleans tables: run
`sh infra/orleans-sql/apply.sh` against it once (it uses the standard `PGHOST`,
`PGPORT`, `PGUSER`, `PGPASSWORD` variables) or recreate the volume.

`apply.sh` applies the scripts in `infra/orleans-sql` in name order and records
each in an `orleans_schema_scripts` table, so it is safe to run on every
deployment and only applies new ones. A database whose schema was applied by
hand is detected and its base scripts recorded as applied. The scripts are the
main-branch copies from the Orleans repository (the version-tagged ones lack
queries the 8.2 runtime needs).

If the client stops at "Loading..." with an SRI `integrity` error for
`dotnet.native.wasm` in the browser console, the incremental build cache is
stale (e.g. after a .NET runtime update): run
`dotnet clean src/BuildingManager.Blazor` and publish again.

## Authentication

The API requires a JWT for all `/api/buildings` endpoints. Obtain one via:

```bash
# Register (auto-logs-in) or log in; self-registration allows Owner, Tenant,
# Manager and SubstituteManager roles only.
curl -X POST http://localhost:5000/api/auth/register -H "Content-Type: application/json" \
  -d '{"email":"you@example.com","displayName":"Your Name","role":2,"password":"S3curePass!"}'
curl -X POST http://localhost:5000/api/auth/login -H "Content-Type: application/json" \
  -d '{"email":"you@example.com","password":"S3curePass!"}'

curl -H "Authorization: Bearer <token>" http://localhost:5000/api/buildings
```

Logging out (`POST /api/auth/logout`) terminates the session grain so the token
stops working immediately, before its expiry. Passwords are stored as PBKDF2
hashes. `Jwt:Secret` (≥ 32 chars) is required configuration: the API refuses
to start without it. It is not in appsettings (nor are the admin seeding
credentials); set it via user secrets or environment variables locally. In
production, set `KeyVault:VaultUri` and the API loads every secret from Azure
Key Vault with the host's managed identity (secret names use `--` separators,
e.g. `Jwt--Secret`, `Auth--AdminPassword`, `ConnectionStrings--OrleansStorage`).

Health: `GET /health/live` answers while the process runs; `GET /health/ready`
(and `/health`) only when the Orleans cluster and its PostgreSQL database are
reachable (503 otherwise). The Orleans dashboard is off unless
`Orleans:DashboardPort` is set; it listens on localhost unless
`Orleans:DashboardHost` is set, and asks for credentials when
`Orleans:DashboardUsername`/`Orleans:DashboardPassword` are set.

### Sessions, refresh and password reset

- Access tokens last 60 minutes; login/register also return a **refresh token**
  (`{sessionId}:{secret}`, only the SHA-256 hash is stored). `POST /api/auth/refresh`
  rotates it — each refresh token is single-use, and the session lives as long
  as its refresh token (7 days). The Blazor client refreshes automatically on
  401 and retries the failed request. Ended sessions are cleared from storage.
- `POST /api/auth/forgot-password` always returns 200 (no account enumeration);
  in Development the reset token is written to the API log by
  `DevLoggingEmailSender`. Elsewhere nothing is sent (a warning is logged,
  never the token) until an email sender is configured (see Notifications).
  `POST /api/auth/reset-password` consumes the single-use token (1 hour validity).
- **Password reset and change revoke every active session** for the account
  (the account tracks its sessions; all are terminated on reset/change).
  `POST /api/auth/change-password` requires the current password and also logs
  out the requesting device — redirect to the login page afterwards.
- The Blazor client covers these flows at `/forgot-password`, `/reset-password`
  (accepts `?email=` and `?token=`) and `/account/password` (linked from the
  app bar).
- **Brute-force protection**: login, register, refresh, forgot-password,
  reset-password and change-password are limited to 10 requests/minute per
  client IP (`RateLimit:AuthRequestsPerMinute`), returning 429 with a
  ProblemDetails body. Session validation fails closed if the session grain
  cannot be reached.
- **Admin seeding**: set `Auth:AdminEmail` / `Auth:AdminPassword` (and optionally
  `Auth:AdminDisplayName`) to have the API seed an Admin account at startup.

### Roles and building access

- **Per-building membership roles**: each building membership carries its own
  `BuildingRole` (`Manager`, `SubstituteManager`, `Owner`, `Tenant`) on the
  user grain, so one person can manage Building A while being an owner or
  tenant in Building B. Legacy memberships without an explicit building role
  fall back to the account role.
- **Account-level role** (`ManagerRole` policy): determines who can create new
  buildings (`POST /api/buildings/{id}/initialize`). Self-registration allows
  `Owner`, `Tenant`, `Manager`, and `SubstituteManager`; creating a building
  grants the creator `BuildingRole.Manager` on that building only.
- **Building management** (`ManageOnly` policy): `Manager` or
  `SubstituteManager` membership on that building (or `Admin`/`CompanyAdmin`).
  Covers building details, units, residents, keys, announcements, finance
  mutations, legal deadlines, assemblies, and access management.
- **Building access** (`BuildingAccess` policy): any member of the building
  (admins bypass access checks). Endpoints: `GET /api/buildings/{id}/role`,
  `GET /api/buildings/{id}/access`,
  `PUT /api/buildings/{id}/access/{email}?role={Owner|Tenant|Manager|SubstituteManager}`,
  and `DELETE /api/buildings/{id}/access/{email}` (self-revocation and removing
  the last manager are blocked).
- **Tenant and PII restrictions**:
  - Finance endpoints (`summary`, `status`, `status/pdf`, `status/xlsx`,
    `payments`, `fee-structures`) are restricted to managers and owners
    (matched by an active `Owner`/`CoOwner` resident record); tenants receive 403.
  - `AllOwners` documents are visible and downloadable only to managers and owners.
  - Resident phones, emails and emergency contacts are hidden from non-managers
    except for the caller's own record (owners may also see other owners'
    primary phone/email, never their emergency contact).

### Building setup: details, units, residents, keys

All under `/api/buildings/{id}`; changes need a management role.

- **Details**: `GET info`, `PUT /api/buildings/{id}` (renaming also updates
  the building list). Blazor: **Edit details** on the building page.
- **Residential community registration (UC-011)**: `GET/PUT registration`
  tracks the legal name (auto-generated `"SZ {Street} {Number}"`), manager ID,
  first assembly date, 15-day statutory filing deadline countdown, submission
  and registration dates, MB, PIB, bank account, and rejection reasons.
  `GET registration/pdf` generates the formal registration application PDF.
- **Professional manager credentials (UC-014)**: `GET/PUT /api/auth/credentials`
  (manager accounts, Blazor `/account/credentials`) tracks the 10-year manager
  license and professional liability insurance (validating ≥ 10,000 EUR coverage,
  ≥ 3-year duration, and annual proof submission), with 90/60/30-day expiry
  reminders from the scheduler.
- **Service providers (UC-024)**: `GET/POST/PUT/DELETE providers` (managers,
  Blazor `/providers`) tracks contractors, multi-category services, 1–5 star
  rating, Preferred/Avoid flags, insurance expiry, and automatic work-order
  job count and spend; integrated as quick-pick dropdowns in Work Orders and
  Finance expenses.
- **Common area reservations (UC-027)**: `GET/POST reservations`,
  `POST reservations/{id}/approve|decline`, `DELETE reservations/{id}` (Blazor
  `/reservations`) provides shared facility booking with overlap conflict
  detection, manager approval/decline notifications, and resident cancellation.
- **Units**: `POST units` adds or updates the unit with that number
  (case-insensitively unique, id preserved); total ownership shares across a
  building cannot exceed 100%, and `DELETE units/{number}` is refused while
  active residents live there. The building page shows the ownership-share
  total and warns until it reaches 100%.
- **Residents**: `GET residents?includeInactive=true` (managers may include
  moved-out history), `POST residents`, `PUT residents/{residentId}`,
  `DELETE residents/{residentId}` (marks inactive with `MovedOutAt`). Supports
  primary/secondary phone, email, ownership share (per-unit co-owner sum
  capped at 100%), and emergency contact name/phone. Adding or updating a
  resident whose email matches an existing account automatically grants
  `Owner`/`Tenant` building access (without downgrading managers). Blazor:
  **Residents** with search, role filter, sorting, moved-out toggle, and
  one-tap phone links.
- **Keys**: `POST keys` (unique label, optional unit), `POST keys/{id}/checkout`
  (with optional recipient ID / document number) and `/checkin` (condition
  `Lost` or `Damaged` leaves the key unavailable and can open a replacement
  work order), `PUT keys/{id}/status` (available / lost / damaged / in repair,
  not while checked out), `GET keys/overdue`, `GET keys/{id}/history`. Blazor:
  **Keys** with hand-out, check-in, lost-key replacement work order creation,
  overdue banner, filters, and history. Key receipts as PDF/SMS are not
  implemented yet.

### Work orders

`/api/buildings/{id}/workorders` (Blazor: **Work Orders**). Anyone with access
reports a problem (description ≥ 10 characters); managers are notified in-app
when a new work order is filed. References are numbered per building and year
(`WO-2026-0001`). Emergency urgency starts the 48-hour intervention window,
shown as a countdown and escalated by the scheduler at 12h, 24h, 40h, and 48h.
Managers update status and add notes (`PATCH .../{id}/status`, notifying the
reporter on status change), and assign contractors, record estimated/actual
costs, or escalate an open work order to emergency (`PATCH .../{id}`). Completed
or cancelled work orders are final. Blazor includes status, category, urgency,
text search, and sorting. Not yet implemented: photos and PDF export.

### Owners' assemblies

`/api/buildings/{id}/assemblies` (Blazor: **Assemblies**). Anyone with access
to the building can read assemblies and minutes; only building managers run
them. One grain per assembly, keyed `{buildingId}|{assemblyId}`.

1. **Schedule** with date, location and agenda (with Serbian housing law
   decision presets for simple, two-thirds, or unanimous majority, or
   informational items). Dates in the past are rejected; less than 3 days'
   notice needs `allowShortNotice`.
2. **Record the notice** (`POST .../{id}/notice`, notifies building members and
   fixes the agenda).
3. **Start** the meeting, at most an hour before the announced time. Units'
   ownership shares are snapshotted as the voting basis.
4. **Attendance** per unit: in person, proxy (holder required), written or
   electronic. Quorum: 51% for a first session, one third for a repeated one.
   Attendance cannot be removed after any voting item has been finalized.
5. **Votes** per present unit and item while quorum is reached; closing an item
   decides it against **present votes** (`AssemblyRules`). Informational items
   finalize as `NotApplicable`.
6. **Complete** (`POST .../{id}/complete`, notifies building members that
   minutes are available): with quorum every voted item must be decided first;
   cannot close without quorum once any decision has been finalized. Without
   quorum a first session can be followed by a repeated session
   (`POST .../{assemblyId}/repeat`) with the same agenda.

The Blazor client prints minutes from `/buildings/{id}/assemblies/{assemblyId}/minutes`,
and both documents are generated server-side as PDFs:
`GET .../{assemblyId}/notice/pdf` (available for all non-cancelled sessions)
and `GET .../{assemblyId}/minutes/pdf`. `GET .../unavailable-owners` (managers)
tracks units that have missed consecutive completed assemblies (flagging 3+
under ZOSZ Art. 44 without automatically excluding them from quorum).

### Announcements

`/api/buildings/{id}/announcements` (Blazor: **Announcements**). Everyone with
access reads the feed (published, not expired, pinned first; emergencies are
highlighted). Managers publish now or at a future time (up to 200-char title,
5000-char body), optionally until an expiry date, pin/unpin
(`PUT .../{announcementId}/pin`) and archive
(`POST .../{announcementId}/archive`, which expires it but keeps it on record).
`GET .../announcements/history` lists everything kept, including scheduled
and expired items. Unpinned announcements are pruned after 12 months.

### Notifications

In-app notifications (the bell in the header, `/api/notifications`): a
per-user grain keyed by the account email keeps the last 100 (dropping the
oldest read ones first). Members and managers are notified on announcements,
new work orders, work-order status changes and emergency escalations, assembly
scheduling/notices/completion/reminders, legal deadlines, overdue keys, and
payment reminders. Endpoints: `GET /api/notifications?limit=`,
`GET unread-count`, `PUT {id}/read`, `PUT read-all`,
`GET/PUT /api/notifications/preferences` (UC-033: per-category mutes, email
delivery toggle, and quiet hours; emergencies and overdue alerts always
override mutes and quiet hours).

Email and SMS go through `IEmailSender`/`ISmsSender`. Configure Azure
Communication Services to send for real: `Email:ConnectionString` +
`Email:SenderAddress` (verified sender) and `Sms:ConnectionString` +
`Sms:From` (E.164; SMS costs apply). Without ACS configured, both email and SMS
log to the console in Development and are dropped with a warning in other
environments. Set `Notifications:SendEmails=true` to also forward in-app
notifications to recipients' email addresses via `INotificationEmailSender`
(disabled by default; respects each user's email toggle and quiet hours).

### Background jobs

A singleton scheduler grain (`ISchedulerGrain`, key `"global"`) runs on an
Orleans reminder every 5 minutes (backed by the reminder table in
`building_manager_orleans`, so schedules survive restarts; each silo wakes it
on startup so the reminder is registered). On every sweep it evaluates
stage-tracked checks so alerts fire promptly without waiting for the next day:

- publishes scheduled announcements when they come due (sets `SentAt`) and
  notifies the building's members;
- reminds members of noticed assemblies at 2 days, 1 day, and within 2 hours
  of start (day-of reminder), tracked per assembly;
- escalates open emergency work orders to managers at 12h, 24h, 40h, and 48h
  (UC-023), tracked per work order;
- alerts managers about overdue keys at 0h, 24h, and 72h past expected return
  (UC-002), tracked per checkout;
- reminds managers of open legal deadlines at 7, 3, and 1 days before due and
  when overdue (UC-012), tracked per deadline;
- alerts managers at 90, 60, and 30 days before their manager license or
  professional liability insurance expires, and when expired (UC-014);
- sends monthly payment reminders once per building on or after the 16th of the
  month for units with unpaid balances (UC-008).

Any caller can trigger a pass with `RunSweepAsync()` (used by tests).

### Legal deadlines

`/api/buildings/{id}/deadlines` (Blazor: **Deadlines**, building managers only;
hidden from navigation for non-managers). Statutory deadlines from the Law on
Housing are offered as templates that pre-fill the form (maintenance program —
end of February, semi-annual report, insurance renewal, first assembly — 60
days, community registration — 15 days, registration update, tenant data — 30
days, appeal — 8 days); anything else is a custom deadline. Deadlines carry a
legal basis, due date and notes; `POST .../{id}/complete` records completion,
which stops reminders.

### Documents

`/api/buildings/{id}/documents` (Blazor: **Documents**). Managers upload
PDFs and images (PDF, PNG, JPG, WebP, GIF, HEIC; 25 MB per file, 1 GB per
building) into folders — registration, assembly minutes, financial reports,
contracts, permits, insurance, other — marked "managers only" or "all
owners". Managers see all documents; owners see and download `AllOwners`
documents; tenants see none and receive 403 on download. Blazor supports folder
filtering and client-side search across file name and description. Content
lives in Azure Blob Storage (`Storage:BlobConnectionString` /
`Storage:ContainerName`; Azurite locally via `docker compose up -d`).
Full-text content indexing and shareable public links are not implemented yet.

### Fees, payments and expenses

`/api/buildings/{id}/finance/...` (Blazor: **Finance**, managers and owners).

- `GET summary?from=&to=`: income, expenses, balance, collection rate (over up
  to 120 months, default 12 inclusive months), and current-month outstanding
  receivables.
- `GET status?year=&month=`: per-unit fee status for a billing month. Due =
  fixed amount + per m² × area, using the fee structure in force by the end of
  that month. Managers see every unit; owners see only their own units; tenants
  receive 403. `GET status/pdf` and `GET status/xlsx` export the same scoped
  table as PDF (QuestPDF) or Excel (ClosedXML).
- `POST reminders?year=&month=` (managers): sends payment reminder notifications
  to owners of unpaid units for that month (also triggered from the Finance UI
  and automatically on/after the 16th of each month by the scheduler).
- `POST payments`: unit, amount, billing month (`month`/`year` — both or
  neither), date received (`paymentDate`, defaults to now, not in the future),
  method, reference, notes, optional client `id` for safe retries.
- `GET ledger?year=&month=` (managers): payments received and expenses incurred
  that month, plus payments received in other months for it.
- `GET payments?unit=&months=`: a unit's payments over the last 1–120 months
  (default 12; owners: own units only).
- `POST expenses`: category, amount, description, vendor, date.
- `POST fee-structure`: name, amount per m², fixed amount, optional
  `effectiveFrom` date (today or later; omitted = now). `GET fee-structures`
  lists them (scheduled, in force, replaced).
- **Semi-annual reports (UC-021 / UC-023)**: `GET /api/buildings/{id}/reports/semi-annual?year=&half=`
  (managers and owners) aggregates period finances, expenses by category, work
  orders and 48-hour emergency compliance, assemblies held, and legal deadlines.
  `POST .../reports/semi-annual/pdf` (managers, Blazor `/reports`) generates a
  formatted QuestPDF report with commentary and recommendations and can archive
  it directly to **Documents → Financial reports**.

## Running in production (Azure)

One deployable: the API container, which is also an Orleans silo. Grain state,
membership, and reminders live in PostgreSQL. `infra/azure/main.bicep` caps
`minReplicas`/`maxReplicas` at 1 while Container Apps runs without VNet peering
on Orleans silo port 11111.

- **Template**: `infra/azure/main.bicep` creates
  - Container Apps (API) and Container Registry
  - PostgreSQL Flexible Server (B1ms, PostgreSQL 16, 7-day backups)
  - Storage account with the documents container
  - Key Vault with the JWT secret, admin seeding credentials and the database
    and blob connection strings; the API reads them at startup with its
    user-assigned managed identity (`KeyVault__VaultUri`, `AZURE_CLIENT_ID`)
  - Log Analytics and Application Insights
  - Static Web Apps (client)
- **Deploy**: `.github/workflows/building-manager-deploy.yml` at the
  repository root (manual run). In order, it:
  - deploys the template
  - builds the image in ACR
  - applies the Orleans schema (`infra/orleans-sql/apply.sh`, opening the
    database firewall to the runner only while it runs)
  - rolls out the new image
  - publishes the client with the API address
- **One-time setup for deploying**: an Entra app registration with a federated
  credential for this repository (environment `production`) and Contributor +
  User Access Administrator on the subscription or resource group (the
  template assigns roles to the API's identity); repository secrets
  `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`,
  `POSTGRES_ADMIN_PASSWORD`, `JWT_SECRET` (at least 32 characters) and,
  to seed an admin, `ADMIN_EMAIL` and `ADMIN_PASSWORD`.
- **CI**: `.github/workflows/building-manager-ci.yml` builds, tests, lints the
  template and builds both images on every push/PR.
- **Configuration**: secrets come from Key Vault; other settings are
  environment variables (`Orleans__ClusterId`, `Storage__ContainerName`,
  `APPLICATIONINSIGHTS_CONNECTION_STRING`, `Cors__AllowedOrigins__0`,
  `Notifications__SendEmails`, `ASPNETCORE_FORWARDEDHEADERS_ENABLED`). Telemetry
  is only sent when the Application Insights connection string is set.
- **Shutdown**: give containers at least 40 s to stop (compose
  `stop_grace_period`, Container Apps `terminationGracePeriodSeconds: 45`).
  A silo that leaves gracefully hands its grains over without errors. A
  replica that is killed outright is declared dead by the others within
  about a minute.
- **Single replica**: a replacement started after a crash waits up to about
  a minute for the dead silo to expire (`Orleans:IAmAlivePublishSeconds`,
  default 30). Two replicas avoid that gap.
- Not yet exercised against a live subscription: expect small adjustments on
  the first deployment, and check that replicas reach each other on the silo
  port (11111) when running more than one.

## Architecture

See [ARCHITECTURE.md](./ARCHITECTURE.md) for the original design. Where it
differs from this README (separate silo host, Redis, SQLite offline sync,
Orleans streams), the README describes what is implemented.

## Key Features

- Orleans virtual actors for building management, scaled out over PostgreSQL
- Blazor WebAssembly client (MAUI/offline mobile app not implemented yet)
- Serbian housing law rules for assemblies (quorum, majorities)

## Requirements

- .NET 8 SDK
- Docker Desktop
- Visual Studio 2022 / Rider / VS Code with C# extension
