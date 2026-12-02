# Gap Analysis — Status & Remaining Backlog

**Updated:** 2026-12-02
**Compared:** `BUSINESS_REQUIREMENTS.md` (v2.0, UC-001..UC-034) vs. `building-manager-dotnet/`.

---

## Current state in one paragraph

The co-hosted ASP.NET Core + Orleans 8 API and Blazor WebAssembly (MudBlazor) client cover the
complete P0 operational workflow plus the core P1/P2/P3 legal, reporting, and operational
features, backed by PostgreSQL (Orleans clustering, grain state, reminders), Azure Blob Storage
for documents, QuestPDF/ClosedXML exports, ACS Email/SMS integrations, Bicep IaC, GitHub
Actions CI/CD, and 214 passing tests. Per-building membership roles, tenant/PII restrictions,
fail-closed session validation, full CRUD UIs, work-order assignment/costs/escalation,
lost-key replacement, community registration (UC-011), manager license & insurance compliance
(UC-014), unavailable-owner tracking (UC-016), legal deadlines (UC-012), service providers
(UC-024), semi-annual activity/financial reports with 48h emergency compliance (UC-021/UC-023),
payment reminders (UC-008), per-user notification preferences & quiet hours (UC-033), common
area reservations (UC-027), and the 5-minute Orleans reminder scheduler are implemented.

---

## 1. Use-case scorecard

Status: **Done** · **Mostly done** · **Partial** · **Missing**

| UC | Feature | Pri | Status | What's implemented / remaining |
|----|---------|-----|--------|-------------------------------|
| 001 | Resident directory | P0 | Mostly done | Search, role filter, sort, tap-to-call, primary/secondary phone, emergency contact, move-out history, role/PII scoping. Missing: offline cache. |
| 002 | Key handout | P0 | Mostly done | Full UI + API, recipient ID number, history, overdue banner & 0h/24h/72h scheduler alerts. Missing: PDF/SMS handout receipt, ID photo. |
| 003 | Resident maintenance request | P0 | Mostly done | Resident report form with description validation (≥10 chars), manager in-app/email notification, dashboard quick action. Missing: photo uploads, offline queue. |
| 004 | Manage work orders | P0 | Mostly done | Yearly refs (`WO-YYYY-NNNN`), status/notes history, contractor assignment, estimated/actual costs, emergency escalation, filters/sort, reporter notification. Missing: photos, PDF export. |
| 005 | Send announcement | P0 | Mostly done | Immediate/scheduled/expiring, pin/archive/history, in-app + optional email fan-out. Missing: recipient targeting (owners/tenants/units), SMS/push, read receipts, attachments. |
| 006 | Record assembly meeting | P0 | Done | Full lifecycle, share snapshots, attendance, present-vote majorities (`AssemblyRules`), informational items (`NotApplicable`), printable & PDF minutes, member notifications. |
| 007 | Notify about assembly | P0 | Mostly done | Notice PDF (all non-cancelled), notice-sent notification, 2d/1d/day-of scheduler reminders, short-notice guard. Missing: per-owner delivery tracking, proxy-form PDF, agenda attachments. |
| 008 | Track fee payments | P0 | Mostly done | Per-unit monthly standing, duplicate check, PDF/Excel export, manual & scheduled (day 16+) payment reminders. Missing: payment receipt download, storno/reversals. |
| 009 | Register new resident | P0 | Mostly done | Full CRUD UI, ≤100% building & per-unit ownership share validation, move-out history, automatic building access link for matching accounts. Missing: email invitation flow, ID upload. |
| 010 | Return key | P0 | Done | Check-in with Good/Damaged/Lost condition, overdue filter, one-click / auto-checked replacement work order for lost or damaged keys. |
| 011 | Register residential community (SZ) | P1 | Done | Auto-generated `"SZ {Street} {Number}"` legal name, 15-day statutory deadline countdown, milestones (MB, PIB, bank account, rejection reason), QuestPDF registration application (`GET .../registration/pdf`), Building Detail UI. |
| 012 | Legal deadlines | P1 | Mostly done | Statutory templates + custom deadlines, completion, manager-only UI, dashboard widget, 7/3/1-day + overdue scheduler reminders. Missing: in-progress/blocked states, cross-building view. |
| 013 | 24/7 problem reports | P1 | Missing | Dedicated 24/7 intake log, SLA response-time tracking. |
| 014 | Manager license & insurance | P1 | Mostly done | 10-year license & ≥ €10k / ≥ 3-year insurance tracking on `UserGrain`, compliance badge & issues, 90/60/30-day scheduler reminders, `/account/credentials` UI. Missing: company-wide manager compliance view and license PDF uploads. |
| 015 | Correct majority voting | P1 | Done | `AssemblyRules` (present-vote Simple/TwoThirds/Unanimous thresholds + UI decision presets). |
| 016 | Unavailable owners | P1 | Mostly done | Tracks consecutive missed completed assemblies per unit, flags 3+ (`GET .../unavailable-owners` + Assemblies UI), without automatic quorum exclusion. Missing: formal assembly exclusion decision record. |
| 017 | Forced administration | P1 | Missing | Assignment, government reports, handover/archive, appeal. |
| 018 | Fee structure | P1 | Mostly done | Current/scheduled/replaced fee list, future effective dates (up to 12 months). Missing: Serbian split categories (current/investment/manager), quarterly/annual frequencies. |
| 019 | Financial summary | P1 | Partial | 12-month (or custom range up to 120m) summary cards, monthly ledger, fee-status PDF/Excel, semi-annual category breakdown. Missing: charts, annual owner statement. |
| 020 | Fee proposal with 3 bids | P2 | Missing | Not implemented. |
| 021 | Semi-annual report | P2 | Done | Pre-populated semi-annual financial, maintenance/48h emergency, assembly, and deadline report (`GET .../reports/semi-annual`), manager commentary/recommendations, QuestPDF export, optional archive to Documents, `/reports` UI. |
| 022 | Owners' Rules (Pravilnik) | P2 | Missing | Not implemented (voting preset exists in Assemblies). |
| 023 | 48-hour emergency | P2 | Done | 48h deadline & countdown, manual escalation, dashboard active-emergencies widget, 12h/24h/40h/48h scheduler escalations, and 48h compliance metrics in semi-annual reports. |
| 024 | Service providers | P2 | Done | Contractor directory (`/providers`), multi-category services, 1–5 rating, Preferred/Avoid flags, insurance expiry, automatic work-order count & spend history, quick-pick integration in Work Orders & Finance expenses. |
| 025 | Record expense | P2 | Partial | Expense recording, monthly ledger, and provider picker. Missing: receipt upload, work-order link, accounting export. |
| 026 | Building documents | P2 | Mostly done | Blob Storage upload/download/delete (25 MB/file, 1 GB/building), folders, `ManagersOnly`/`AllOwners` access control (tenants blocked), filename/description search. Missing: full-text content indexing, shareable links. |
| 027 | Reserve common areas | P3 | Done | Facility booking (`/reservations`), overlap conflict detection, manager approve/decline with notifications, resident cancellation, PII scoping. |
| 028 | Online payment | P3 | Missing | Not implemented (Serbian IPS QR / payment provider). |
| 029 | Digital voting | P3 | Missing | Owners voting directly with re-auth and live tally. |
| 030 | Multi-building dashboard | P3 | Partial | Building switcher and single-building operational widgets. Missing: cross-building portfolio rollup and bulk actions. |
| 031 | Substitute delegation | P3 | Partial | `SubstituteManager` per-building role supported. Missing: time-bounded delegation, scope, power-of-attorney document, audit log. |
| 032 | Financial report generator | P3 | Partial | Monthly fee-status PDF/Excel and semi-annual activity/financial PDF report implemented; custom annual statements remain. |
| 033 | Notification preferences | P3 | Done | Per-user category mutes, email delivery toggle, quiet hours (`GET/PUT /api/notifications/preferences` + Preferences panel on `/notifications`), with emergency/overdue override. |
| 034 | Offline sync | P3 | Missing | WebAssembly client is online-only; MAUI mobile wrapper (`BuildingManager.Blazor.Mobile`) is an unwired stub. |

---

## 2. Security, architecture & operational backlog

- **Self-registration policy**: `POST /api/auth/register` still allows self-registering with `Manager` or `SubstituteManager` account role (which only allows creating one's own buildings; access to other buildings is granted per building). Consider restricting manager registration to invitation/approval if deploying as a multi-tenant SaaS.
- **Multi-company isolation**: `CompanyAdmin` currently behaves like `Admin` across all buildings because there is no `Company`/organisation entity yet.
- **Multi-replica Orleans scale-out**: `infra/azure/main.bicep` caps Container Apps at 1 replica until VNet peering exposes Orleans silo port `11111` between replicas.
- **Localization**: Serbian Latin/Cyrillic + English UI strings and locale-aware date/number formats are not implemented yet.
- **Dead code cleanup**: `BuildingManager.Core/Entities/` (and unused repository/value-object remnants) and the unwired `BuildingManager.Blazor.Mobile` stub remain in the repository.
- **Grain state growth**: Work orders and key history live inside `BuildingGrain`; partitioning work orders by year (as done for `IFinanceGrain`) and adding list pagination will be needed for very large multi-year buildings.
- **Compliance & audit**: Audit log for votes/finance/keys/access changes, email verification, MFA, account lockout, and ZZPL data export/erasure.
