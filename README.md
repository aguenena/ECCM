# ECCM web app (ASP.NET Core Blazor) — Phase 1: DG + IFIA

Built from `..\ECCM_mockup.html` on the live **AmSpecApps.eccm** data loaded by `..\migration\sp_to_eccm.py`
(824 credentials: DG 324, IFIA 500 · 636 employees · 344 files in `appeccmst/eccm-credentials`).

```
ASP\
  Eccm.sln
  ..\sql\app\05_eccm_app_schema.sql      run once in AmSpecApps (after 01 + 02)
  Eccm.Web\                       Blazor Web App, Interactive Server, .NET 10
    Program.cs                    auth (Entra or Dev), DI, endpoints
    Auth\                         Entra groups -> roles, Dev sign-in, data scope (cfg_user_rights)
    Data\                         Dapper repositories on the eccm views / tables
    Services\                     status rules, eligibility, Blob, scope picker, clock
    Endpoints\                    /files, /evidence, /export/*.csv, /api/eligibility, sign-in/out
    Components\Pages\             one page per mockup screen
    wwwroot\css\eccm.css          the mockup design system, copied verbatim (do not edit)
```

## Screens (mockup → route)

| Mockup | Route | Data |
|---|---|---|
| Home / compliance dashboard | `/` | DG + IFIA programme status, expiring 90 d, needs attention, recent shipments |
| Verification queue | `/verification` | credentials not approved (ECCM-typed + in-date SharePoint rows); approve / reject with reason; only verifiers (grant *Verify*), never the uploader or the person themselves |
| Renewal calendar | `/calendar` | week grid of expiries and shipments + next 90 days |
| DG shippers | `/dg` | employee flag "DG shipper" (catalog) × current DG certificate (Not eligible / At risk ≤ 60 d or unverified / Eligible) |
| Shipments, Checklist F 101, PDF preview | `/shipments`, `/shipments/new`, `/shipments/{id}`, `/shipments/{id}/print` | new tables `dg_shipments`, `dg_shipment_answers`, `dg_shipment_evidence`; 31 items, evidence uploads to Blob `SHIP/{no}/…` |
| IFIA / TICC certificates | `/ifia` | certificates, gap list (expected by Applies to, or holding one, without a valid one), coverage by location |
| Employee register / card | `/employees`, `/employees/{id}` | `v_employee_register`; card = credentials (current + history), documents (open / download from Blob, logged), flags, history |
| Add credential | `/credentials/new?employee=&type=` | inserts `employee_credentials` (source `ECCM`, pending) + file to `{doc_code}/{hr_id}/ECCM-{id}/{file}` with index tags |
| My credentials (self-service, PWA) | `/me` (also `/m`) | **any signed-in AmSpec account**: own certificates newest first, upload a new one with the phone camera, see returned uploads and the reason; own records only (found by work e-mail) |
| Eligibility check | `/eligibility`, `GET /api/eligibility?employee=&site=&date=` | `cfg_site_requirements` (seeded: DG air / road / sea activities) |
| Site requirements | `/site-requirements` | matrix + add / remove rows (admin) |
| Reports | `/reports` | by region / country, by programme, by location; CSV exports |
| Credential catalog | `/catalog` | `inf_doc_types` (+ validity, lead days, image rule, class, scope, verifier, phase) and categories; admin edit / add type |
| Privacy rules | `/privacy` | `cfg_privacy_rules` (DRAFT, edit / confirm) + `cfg_retention_policy` |
| Users & scope | `/admin` (admins) | `cfg_user_rights` grants + audit log `log_app_audit` |
| Rollout phases | `/rollout` (admins edit) | `inf_rollout_phases` × `cfg_phase_items` (group / type / feature) × `cfg_phase_scope` (Global / GeoRegion / country / region / state / area / office), `inf_areas`; matrix by office |
| Sync status | `/sync` | `log_sync_runs`, `log_sync_exceptions`, `cfg_rollout_plan` (a view over the roll-out phases since sql\10) |
| How it's built | `/about` | |
| Sign-in log | `/admin/sign-ins` (admins) | `log_sign_in` (sql\11): sign-ins, failed sign-ins, sign-outs, idle sign-outs, *No access* page; IP and browser |
| Delegations | `/delegations` (admins; managers for their own team; stewards for their own grants) | **team**: `cfg_manager_delegations` (sql\11) - the backup gets the manager's whole team with the MANAGER role through `v_manager_access` (access via `DELEGATED`), never their own record; **grant**: dated copy of one grant in `cfg_user_rights` with `delegated_from`; both at most cfg `DELEGATION_MAX_DAYS` (90), end by themselves, no re-delegation |
| Release log | `/admin/releases` (admins) | `adm_app_release` × `adm_release_change` (sql\11) |
| Help: User guide, Cheat sheet | `/guides/user-guide`, `/guides/cheat-sheet` (any signed-in account) | Letter PDFs in Blob `appeccmst/eccm-guides` (`Eccm:GuidesContainer`), uploaded by `upload_guides.ps1` from `..\documentation\guides` |

**Side rail (0.2.0, same as LEMS / W&M):** the **Admin** group shows only to ECCM_App_Admins (Users & scope, Sign-in log, Delegations, Rollout phases, Release log, Sync status, How it's built); a grant holder whose role may delegate, or who holds a delegation, sees *Delegations* alone. Rollout phases and How it's built are still open to every user by address; Sync status is admin-only. **Help** (everyone): User guide and Cheat sheet (PDF, new tab). Footer: `ECCM v<version> · <credentials> credentials · <employees> employees` in the selected scope (active staff). Code version: `Services\EccmInfo.cs` (`EccmInfo.Version`) and `<Version>` in the csproj; add release notes for every version (sql\11 pattern).

The top-bar **Scope** picker narrows every page to a region, country or location inside the user's rights.

## 1. Database (once)
Run `..\sql\app\05_eccm_app_schema.sql` in **AmSpecApps** (re-runnable). It adds: reject columns on
`employee_credentials`, catalog columns on `inf_doc_types` / `inf_doc_categories` (DG validity IATA 24 / DOT 36 / IMDG 36 months),
cfg keys (`APP_EDIT_SP_ROWS_YN` = 0, `DG_RENEWAL_WINDOW_DAYS` 60, `IFIA_RENEWAL_WINDOW_DAYS` 90, `UPLOAD_MAX_MB` 20, blob path patterns),
the DG shipment tables + F 101 items + evidence types, `cfg_site_requirements`, `cfg_privacy_rules` (10 DRAFT rows),
`log_app_audit`, views `v_employee_register` and `v_dg_shipments`. The loader never writes these columns.

Then run `..\sql\app\11_eccm_admin_help.sql` (0.2.0: sign-in log, release log, `DELEGATION_MAX_DAYS`) and upload the guides with `upload_guides.ps1`.

## 2. Run locally (Dev sign-in)
1. .NET 10 SDK (Visual Studio 2026 / `dotnet --version` ≥ 10). Only .NET 8 or 9? set `<TargetFramework>net8.0</TargetFramework>` in `Eccm.Web.csproj`; nothing else changes.
2. `az login` (or sign in to Visual Studio) as an account that can read/write AmSpecApps schema eccm (e.g. a member of ECCM_App_Access / ECCM_App_Admins) and has **Storage Blob Data Contributor** on `appeccmst` (Data **Owner** also lets the app set blob index tags; without it tagging is skipped and the nightly `--lifecycle-only` run tags the files).
3. `cd ASP\Eccm.Web` → `dotnet run` (profile **Eccm.Web (Dev sign-in)**) → https://localhost:7241.
   Or double-click **`build.bat`** (builds `Eccm.sln`; `build.bat Release` for release) and **`run.bat`** (Dev sign-in; `run.bat entra` for Entra) in the ASP folder - both switch to their own folder first, so they work from anywhere.
   `appsettings.Development.json` sets `Eccm:AuthMode = Dev`: every request is signed in as `Eccm:DevUser` (admin unless `Eccm:DevIsAdmin = false`). Dev mode refuses to start outside the Development environment.

## 3. Entra sign-in (test and Azure)
1. App registration **ECCM Web** (tenant fddf0fb0-…): platform *Web*, redirect `https://localhost:7241/signin-oidc` and `https://<app host>/signin-oidc`, front-channel logout `/signout-callback-oidc`, ID tokens on.
2. Token configuration → **groups claim** (Security groups, emit as Group ID). Or define app roles `ECCM.User` / `ECCM.Admin` and assign the two groups.
   Group ids are in `appsettings.json` (`Eccm:AccessGroupId` = ECCM_App_Access 56e4acf4-…, `Eccm:AdminGroupId` = ECCM_App_Admins 5d2f0201-…).
3. Put the client id in `AzureAd:ClientId`; run with profile **Eccm.Web (Entra sign-in)**.
4. Azure (App Service or Container Apps, like AMS Web / IEC / LEMS): system-assigned managed identity → add it to **ECCM_App_Access** (gets the AmSpecApps grants of `..\sql\migration\03_eccm_grants.sql`) and give it Storage Blob Data Contributor (+ Owner for tags) on `appeccmst`. Connection string stays `Authentication=Active Directory Default`; for a user-assigned identity set `Eccm:ManagedIdentityClientId` and add `User Id=<client id>` to the connection string. Set `Eccm:AuthMode = Entra` and `ASPNETCORE_ENVIRONMENT = Production`.

## 4. Releasing a version (container app eccm-web, like wm-web / iec-web)
Once: `..\documentation\web app\azure_setup.bat -DryRun`, then without `-DryRun` (resource group `rg-eccm-web`, registry `amspececcmweb`,
environment `cae-eccm-web`, identity `eccm-web` in ECCM_App_Access + blob role on appeccmst, Entra app *ECCM Web*, container app `eccm-web`).

Git: **ASP is its own repository** (`ASP\.git`, branch main, pushed to https://github.com/aguenena/ECCM - only the web app).
The outer `ECCM` repository (sql, migration, documentation) stays **local only** and ignores ASP; every release commits and tags it
with the same `vX.Y.Z`. One time: `make_asp_repo.bat` (keeps the ASP history).

Every version:
1. **`new_release.bat`** (next patch) or `new_release.bat 0.3.0 -Title "..."`: sets `<Version>` in `Eccm.Web.csproj` (the app shows it),
   lists the `sql\app` scripts changed since the last tag, writes `sql\app\NN_eccm_release_<version>_notes.sql` (release notes pre-filled
   from the commits, with TODO lines) and **`release_vXYZ.ps1` / `.bat`**.
2. Fill the TODO lines in the notes script; run the BEFORE scripts and the notes script on AmSpecApps (SSMS), or add `-RunSql` in step 3.
3. **`release_vXYZ.bat`** (`az login` first): build (Release) -> commit + tag `vX.Y.Z` -> push the branch, `main` (moved to the release when it is a fast-forward) and the tag to GitHub (`origin` = https://github.com/aguenena/ECCM) -> deploy to Azure
   (`release.ps1`: `az acr build`, new revision with the app settings and `ECCM_RELEASE_*`) -> upload the Help guides -> marks the
   version *Released* in `eccm.adm_app_release` (needs the SqlServer PowerShell module; otherwise it writes `_archive\releases\cut_vX.Y.Z.sql` for SSMS).
   `-SkipRelease` = build + commit + tag + push only.

`release_core.ps1` holds the steps; the generated `release_vXYZ.ps1` only holds the version, title, commit text and SQL list, so it can be edited by hand.
`release.bat` alone redeploys the current commit.

## Rules the app applies
- **Access** (06 security model, `..\sql\app\06_eccm_security.sql`): ECCM_App_Admins see everything. Everyone else gets the union of
  - **grants** in force today (`eccm.v_user_rights_effective` = `cfg_user_rights` × `cfg_role_permissions`): role STEWARD / VIEWER / ELIG / PRIVACY, scope ALL / GEO / COUNTRY / REGION / STATE / LOCATION (+ sub-locations) / TERMINAL × credential type or all, ticks *add / edit*, *verify*, *open documents*, *sensitive (C4)*, optional valid from / to;
  - **MANAGER** (automatic): the HR reporting line and / or branch managers (`cfg MANAGER_SCOPE`, `MANAGER_*`), materialised in `eccm.map_manager_access` by `eccm.sp_refresh_manager_access` (run by `sync_security_refs.py`);
  - **SELF** (automatic): own records.
  - **Delegations** (sql\11, page *Delegations*): a manager can hand the whole team to a backup for a period (`eccm.cfg_manager_delegations`, read by `eccm.v_manager_access`), a steward one grant. Re-running 06 resets `v_manager_access`: run 11 again after it.
  A credential matches through the employee's home place **or** its issuing place (`eccm.v_credential_access`); employees through `eccm.v_employee_access`. The app loads these once per session and again on each 2-minute refresh. No path = no data (fails closed).
  People with a grant or a team get into the app without being in ECCM_App_Access (`Eccm:AutoAccess`, default true). Users & scope → *Managers* lists the automatic managers; grants show *review due* (cfg `ACCESS_REVIEW_DAYS`) and last use.
- **SharePoint rows** (DG / IFIA PowerApps) are read-only in the app during the parallel run (`APP_EDIT_SP_ROWS_YN = 0`), except verification; the delta load keeps them in sync.
- **Correcting details** (Employee card → Credentials → *Edit details*): admins, or a credential steward whose *add / edit* grant covers the type and place (e.g. DG steward for the location; never their own record). Fields: category, issuer, certificate number, issued / expires, remarks; any source, pending or verified. Needs `..\sql\app\07_eccm_credential_edit.sql`. Sets `edited_in_eccm_YN` / `edited_by` / `edited_on`; the loader then keeps those ECCM values for SharePoint rows (the PowerApp itself is not updated). Logged as `CRED_EDIT` with before → after. A steward's correction of a verified record sends it back to the Verification queue; whoever made the correction can't verify it. Records typed in ECCM have `source_system = 'ECCM'` and are never touched by the loader.
- **Credential hierarchy** (`..\sql\app\08_eccm_credential_hierarchy.sql`, 2026-11-19): **Group → Type → Variant**. 7 groups in `eccm.inf_doc_groups` (Personal & Identity, Professional Certifications, Security & Access, Safety Training, Technical Competency, Fitness for Duty, Medical & Health), each with a data class and, for FFD / Medical, *confidential*. The group is the security profile: `eccm.cfg_group_access` sets per role NONE / STATUS / DETAILS / FILES plus upload / verify (Credential catalog → *Credential groups · security*, admins). A type's class is never below its group's. Variants = `inf_doc_categories` (labelled *Variant*). Grants can cover one group (Users & scope → *Documents*). New scope levels PORT (+ its terminals) and CITY; `eccm.inf_ports` is loaded by `sp_to_eccm.py`; Port Security Pass takes PORT / CITY / STATE / COUNTRY per credential (`employee_credentials.scope_level`), Terminal Security Pass = TERMINAL. Since 08 ECCM owns the whole catalog (`eccm_owned_YN`): the loader only inserts rows SharePoint creates later. Planned types (ids 1000+) are inactive until their wave (Phase P1–P7).
- **Roll-out phases** (`..\sql\app\10_eccm_rollout_phases.sql`, 2026-11-19; same idea as LEMS *Modules & phases*): page **Rollout phases** (`/rollout`, admins edit, everyone can look).
  A phase (user-defined code, e.g. P1, P8) = **WHAT** credential groups / types (type item beats group item; *Exclude* takes one type out of a group)
  × **WHERE** scope rules (Global / GeoRegion / country / region / US state / **area** = user-defined office group / office + its sub-locations), each on or off with an optional
  go-live date; the **most specific rule wins** for an office (Office > Area > State > Region > Country > GeoRegion > Global; tie = off) × **WHEN** status
  (Pilot / Live / Complete = on; Planned / Build / On hold / Cancelled = off).
  Effect: a credential type that is in a phase is offered (Add credential, My credentials, expected / gap lists, Applies-to programme membership) only where a live phase covers it
  at the employee's office (admins can still add, flagged); types in no phase follow catalog *Active* only; records are never hidden. Catalog *Phase* picks from the phases and
  saving a type with a phase adds it to that phase. *By office* tab = effective matrix (hover = deciding rule). Views for Power BI / loader: `v_rollout_phase_location`,
  `v_rollout_phase_types`, `v_rollout_type_location`, `v_rollout_feature_location`; `eccm.cfg_rollout_plan` is now a view (old table kept as `cfg_rollout_plan_v1`), so
  `sp_to_eccm.py` loads terminals / ports unchanged (GEO / GLOBAL rules count there only with *load AIMS terminals*).
  Seed: **P1 DG / IFIA - NAM** = today's scope (USA, CAN, PRI, VIR, BHS, BES), status Pilot; P2 – P7 = the roll-out waves (ECCM_Rollout_Plan_Waves.xlsx v2).
  The side rail lists only types rolled out in the user's selected scope; a group with none is hidden.
- **DG shipments** are a **feature of DG credentials**, not a phase: `eccm.inf_app_features` DG_SHIPMENTS, switch `enabled_YN` (Credential catalog → DG → *Feature* →
  Switch on / off, admins; audit FEATURE_ON / FEATURE_OFF). Seeded **off**. On = live wherever DG is rolled out (side rail under *DG shippers*, Home, calendar);
  off = hidden for everyone and no new shipments. cfg `SHIPMENTS_ENABLED_YN` is only read before sql\10 has run.
- **Verification**: only people with a **Verify** grant (`cfg_user_rights.approve_YN`) for that credential type and the employee's scope, or ECCM_App_Admins; never the uploader or the employee themselves. Works for SharePoint records too: approving / rejecting sets `reviewed_in_eccm_YN = 1` and the loader then keeps the ECCM approval / rejection (other fields still follow SharePoint). Approved records lock; reject keeps the row (`deleted_YN = 1` + reason) for history.
- **Uploads**: catalog image rule (Required / Optional / Not allowed); C4 types never store an image or number; C3 images hidden where the country rule says so. Files never move; the loader's lifecycle job tiers them.
- **DG shipment**: shipper and checker are two people, each with a verified, unexpired DG certificate for the mode on the ship date, else BLOCKED; any "No" → REJECTED; attestation needs the required evidence and a tracking number, and can't be done by the shipper or checker.
- Every approval, rejection, upload, document view, export and config change is written to `eccm.log_app_audit`.

## Job title, function and "Applies to"
- The loader copies **job title** (census `jobTitle`), **department** and **function** (census `customArea3`: LAB, OPS, INSPECTOR, ...) onto every matched / census employee (`inf_employees.job_title`, `department`, `function_code`; run 05 first, then a loader run).
- Credential catalog → each type has an **Applies to** row: add a Function and / or Job title, *required* or *optional*. A type with no rows applies to everyone.
- Used by: **My credentials** (only types that are ticked *Employee upload* **and** apply to the person's function / job title can be uploaded; missing *required* ones are shown as "Expected for your role"), the employee card tab **Role requirements**, and the Function filter on the employee register.

## Programmes: employee flag or "Applies to"
- Credential catalog → **Employee flag** (`inf_doc_types.employee_flag_code` / `employee_flag_label`, seeded by 05: DG → `DG_SHIPPER` "DG shipper"; IFIA and the rest have none).
- Type **with** a flag: only flagged people are in the programme (DG shippers page, status, counts, exports). Stewards set / clear the flag on the employee card (tab *Flags & HR*); it is written to `eccm.employee_flags` with `source_system = 'ECCM'` and audited (`FLAG_ON` / `FLAG_OFF`).
- The loader still loads the SharePoint flags, but never overwrites a flag row set or cleared in ECCM (`WHEN MATCHED AND t.source_system <> 'ECCM'`).
- Type **without** a flag (IFIA): the programme = people a *required* **Applies to** rule matches (e.g. Function · INSPECTOR, or All employees) plus everyone holding one. With no Applies-to rows it is just the holders, so add the IFIA rules in the catalog to get a gap list. The SharePoint IFIA_ELIGIBLE flag is no longer used.

## Self-service page `/me`
- Same app, own minimal layout (no navigation rail). Policy `EccmSelf` = any signed-in account in the tenant; it does not need ECCM_App_Access.
- The person is found by work e-mail (`inf_employees.work_email`, census `workEmail`); every read and upload uses that employee id only, never one from the page. `/files/{id}` lets them open their own files.
- Types they may upload: catalog column **Employee upload** (`inf_doc_types.self_upload_YN`, seeded for DG + IFIA; C1 / C2 only). Uploads arrive in the Verification queue as `source_system = 'ECCM'`, pending, with remarks "Uploaded by the employee (self-service)".
- Upload: **Take photo** opens the phone camera (back camera; on a desktop browser it shows the file picker), **Choose file** picks a photo or PDF.
- One document per certificate: **one PDF**, or **a photo** with an optional **2nd photo** for the back side. The browser resizes each photo to max 2400 px and converts it to JPEG (also PNG / HEIC where the browser can read it). One photo is stored as that JPEG; two photos are joined into **one PDF**, one A4 page per photo (`Services\PhotoPdf.cs`, no extra package). Stored as `{doc}_{hr_id}_{issued}.jpg` / `.pdf`. Thumbnails with *Remove* before sending; the size limit applies to the stored file.
- Safeguards: file size cfg `SELF_UPLOAD_MAX_MB` (default 10, never above `UPLOAD_MAX_MB`), checked in the browser and again on the server; no second record for the same type / category / issue date; the same file (SHA-256) can't be uploaded twice.
- Employees can **delete** their own upload while it is not verified (soft delete: `deleted_YN`, `withdrawn_by / withdrawn_on`, files `delete_reason = 'WITHDRAWN'`; the blob stays for audit). SharePoint records can't be deleted here.
- "Issued by" only lists the issuers linked to the type in the catalog (`eccm.cfg_doc_type_cert_bodies`, seeded by 05 from the SharePoint links and from issuers already used on certificates; admins add / remove them on the Credential catalog page).
- Needs everyone in `inf_employees`: run the loader once with the census roster (below).

## Everyone in the employee register (census roster)
`migration\sp_to_eccm.py` now also loads **every HR census employee** (AmspecMDM `hr.dat_employees`) for the roster countries
(config `roster.countries`, default `mdm_countries` = USA, CAN, PRI, VIR) on each full / delta run, or alone with
`python sp_to_eccm.py --roster-only`. People without a SharePoint record get `source_system = 'MDM'`, `match_status = 'MDM_ONLY'`
(new rows only for active people; leavers are updated). When such a person later appears in SharePoint (certificate or DG / IFIA flag)
their row is handed over to SharePoint and keeps its `employee_id`. Switch off with `"roster": {"census_all": false}`.
After the Workday cutover (`HR_SOURCE = WORKDAY`) this step is skipped; the Workday roster load replaces it.

## Not built yet (later phases)
E-mail / Teams alerts (Azure Functions worker), SharePoint write-back, OCR, AIMS-side call of the eligibility API (API key `Eccm:EligibilityApiKey`, header `X-Api-Key`), Workday cutover screens, rights-request workflow.

## Build note
The code was written without a .NET SDK in the authoring environment, so it has **not been compiled yet**. First `dotnet build` may show a few compile errors to fix; report them and they will be corrected.
