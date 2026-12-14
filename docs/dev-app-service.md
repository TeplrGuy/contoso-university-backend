# Dev App Service hosting

This is a read-only, synthetic-data Dev release, not Production enablement.
Production, QA and Staging startup remain blocked. The isolated LocalDB
Development behavior and its startup safeguards are unchanged.

## Required configuration

Linux App Service uses the supported `DOTNETCORE|10.0` stack and the
framework-dependent ZIP's `ContosoUniversity.API.dll` at its root.
App Service must enforce HTTPS and private ingress; only the frontend VNet
integration may reach the backend. Do not configure cloud `Development`.

| App setting | Value |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `AzureDev` |
| `Hosting__Mode` | `AzureDev` |
| `Authentication__TenantId` | `16b3c013-d300-468d-ac64-7eda0820b6d3` |
| `Authentication__Audience` | `db36f240-838a-4ef2-839a-ed3fb19eab0e` (approved dedicated API, v2 tokens) |
| `Authentication__FrontendClientId` | Frontend system-assigned MI's application/client ID, **not** principal/object ID |
| `Database__ExpectedName` | Exact approved synthetic Dev SQL database name |
| `AZURE_CLIENT_ID` | SQL UAMI client ID when selecting the approved user-assigned SQL identity; absent for system-assigned SQL identity |
| `ConnectionStrings__ContosoUniversityAPIContext` | `Server=tcp:<server>.database.windows.net,1433;Database=<database>;Authentication=Active Directory Managed Identity;User Id=<SQL-UAMI-clientId>;Encrypt=True;TrustServerCertificate=False` |

Use the connection string as an app setting with the name above. Do not use
App Service's SQL connection-string type, which can select a different
configuration key. No credentials are accepted. For the approved SQL UAMI,
`AZURE_CLIENT_ID` and connection `User Id` must both be valid, matching GUIDs.
That UAMI must actually be attached to this backend App Service. For a
system-assigned SQL identity, omit both settings. A partially configured or
mismatched identity is rejected; no `DefaultAzureCredential` fallback exists.
Invalid settings fail before any listener starts; values are not printed.
Dev mode never runs `EnsureCreated`, a migration, or a seed on startup.

## Frontend identity contract

The separately approved dedicated backend Entra API registration exposes an
application role `University.Read` (`allowedMemberTypes: ["Application"]`).
Require assignment on its service principal and assign this role to the
frontend system-assigned managed identity. This repository does not create
registrations, identities, role assignments or grants.

Frontend settings:

- `Api__BaseUrl=https://<backend-private-host>/` (trailing slash).
- `Api__Scope=api://db36f240-838a-4ef2-839a-ed3fb19eab0e/.default`.
- `ASPNETCORE_ENVIRONMENT=AzureDev`, `Hosting__Mode=AzureDev`.

The frontend obtains a system-assigned MI token server-side and sends
`Authorization: Bearer <token>`; it never exposes tokens in HTML/browser
storage. The backend verifies the signature using HTTPS Entra metadata,
tenant-bound v1/v2 issuer, exact audience, lifetime, `University.Read` role
and exact `azp`/`appid` frontend client ID. Delegated `scp` tokens are rejected.
For v1 tokens, the audience is generally the dedicated `api://...` URI; for
v2 tokens, it is the backend application client-ID GUID. Configure the exact
issued audience; ARM/Graph audiences are not accepted.

All `/api` endpoints require this identity. Anonymous/invalid tokens return
401; wrong caller/role/delegated tokens return 403. Even an authorized caller
cannot POST/PUT/PATCH/DELETE in AzureDev (403). UI mutation controls are not
the API's security boundary. Existing read payloads/routes are unchanged.

`GET /health/live` is anonymous and SQL-independent. `/health/ready` is
anonymous and checks reads of all five application tables. It returns generic
200/503 status without SQL, token or configuration details. Keep both behind
private ingress. Liveness does not establish database or identity readiness.

## Reviewed initial schema and explicit synthetic fixture

The deployment identity, never the API identity, applies the three immutable
`database/*.sql` assets from the **same successful protected-main build** as
the application. Validate each against `manifest.json`'s `schemaScripts`
SHA-256 before execution. Use authenticated Azure SQL tooling with an Entra
access token obtained by the approved WIF identity; never log/pass a token
on the command line. `Invoke-Sqlcmd -AccessToken` supports in-memory tokens.
Keep database names constrained to letters/digits/underscore/hyphen before
SQLCMD substitution. Pass the exact database both as connection database and
SQLCMD `DatabaseName`; never run against `master`.

Execution order:

1. `001-dev-baseline.sql`: `DatabaseName=<approved-dev-database>`. Only an
   empty dedicated database is accepted initially; schema creation and its
   version marker are transactional. Rerunning the same baseline is a no-op.
2. `002-dev-synthetic-records.sql`: same variable. Explicitly approved,
   optional single synthetic instructor/department/course/student/enrollment.
   The first seed rejects nonempty tables; later executions are no-ops.
3. `003-dev-runtime-access.sql`: additionally set
   `BackendClientId=<selected-backend-SQL-MI-clientId>` (not principal/object ID
   or the API registration client ID,
   per current `CREATE USER` documentation, section K).
   Creates only the contained SQL user, without directory lookup, and grants
   SELECT on the five application tables. It denies writes and schema
   creation/alteration. It rejects an existing mismatched principal.

The third script's external-principal syntax requires Azure SQL and cannot
be verified by LocalDB. The first two scripts are tested against real
isolated LocalDB, including repeat execution and wrong-database rejection.
Grant no `db_owner`, `db_ddladmin` or broad writer role to the API. Remove any
bootstrap-only network ingress in `finally`, even if schema deployment fails.

This is an initial baseline, **not** an upgrade of an existing database or an
EF migration history. Reject existing schemas rather than resetting them.
Future schema changes require a new versioned, reviewed, backward-compatible
migration and rollback/restore assessment. Startup must never apply it.
`dotnet ContosoUniversity.API.dll --export-dev-schema` emits the current EF
DDL without making a connection, for review against the baseline. This is a
CLI export, not an HTTP database administration route.

## Validation and release eligibility

CI audits all transitive packages (high/critical and absent advisory data
block), builds/publishes .NET 10, runs the six original startup guards,
AzureDev process smoke, signed-JWT integration/negative tests, real isolated
SQL schema/seed/read integration and package-integrity regressions. The
test bundle includes its SQL scripts. A Windows x64 LocalDB installation is
required for SQL integration; do not skip a failed SQL test to obtain green.

For local replay:

```powershell
dotnet build .\tests\ContosoUniversity.StartupTests\ContosoUniversity.StartupTests.csproj -c Release -o .\artifacts\tests
dotnet publish .\src\ContosoUniversity.API\ContosoUniversity.API.csproj -c Release -o .\artifacts\tests\api
dotnet vstest .\artifacts\tests\ContosoUniversity.StartupTests.dll /Platform:x64
.\tests\dev-hosting-smoke.ps1 -Assembly .\artifacts\tests\api\ContosoUniversity.API.dll
```

An optional `CU_FRONTEND_ASSEMBLY` absolute path adds actual frontend
list/search/detail HTTP checks against that SQL-backed API. On ARM Windows,
`CU_DOTNET` may identify an already-installed x64 dotnet host for both app
processes; the VSTest host must also run x64 for LocalDB. The optional
frontend check is not claimed as a hosted CI gate unless configured there.

The packaging artifact remains `backend-package-validation-<buildId>`.
`releaseEligible=true` is emitted only for exact-repository non-PR
`refs/heads/main` output after those job checks; it is a **Dev-only
candidate** (`allowedEnvironment=Dev`, `productionEligible=false`).
The release pipeline must independently verify repository, definition ID,
successful **entire** build (including Test Plans runner job), exact protected
main source SHA and native required checks/human review, archive and schema
hashes. Do not deploy PR artifacts, failed/partial builds, or `latest`.

After deployment verify real frontend MI token acquisition, authorized API
reads, anonymous/wrong-identity rejection, live/ready and frontend page
rendering. These cloud checks and scoped SQL permission verification remain
deployment gates; local tests do not establish cloud readiness.

References:
[App Service managed identity to SQL](https://learn.microsoft.com/azure/app-service/tutorial-connect-msi-sql-database),
[protected ASP.NET Core API](https://learn.microsoft.com/entra/identity-platform/scenario-protected-web-api-app-configuration),
[Azure SQL external users](https://learn.microsoft.com/sql/t-sql/statements/create-user-transact-sql).
