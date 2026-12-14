# Contoso University Backend

The [agentic task-to-PR proposal](docs/agentic-task-to-pr.md) describes a bounded
demonstration that would turn one approved issue into a minimal, tested draft PR
while preserving human merge ownership and independent review/security gates.
The proposed workflow is not yet included or dispatchable.

The API owns students, instructors, courses, departments and the SQL schema.
The [v1 HTTP contract](./docs/contracts/http-v1.md) documents the existing
consumer interface. Explicit read-only AzureDev hosting is described in the
[Dev deployment contract](./docs/dev-app-service.md); Production remains blocked.
See [source attribution](./NOTICE.md).

## Build and validate

Run these commands from the repository root in PowerShell:

```powershell
dotnet --version
dotnet build .\src\ContosoUniversity.API\ContosoUniversity.API.csproj -c Release
.\tests\startup-guards.ps1
dotnet publish .\src\ContosoUniversity.API\ContosoUniversity.API.csproj -c Release --no-restore -o .\artifacts\backend
.\tests\startup-guards.ps1 -Assembly .\artifacts\backend\ContosoUniversity.API.dll
```

`global.json` selects SDK `10.0.405` for the local build. The `net10.0`
framework-dependent output requires the .NET and ASP.NET Core 10 runtimes.
The backend uses EF Core 10 and SqlClient 6.1. The startup guards exercise
rejected configurations without connecting to SQL. Verify SQL-backed behavior
separately against the dedicated fixture.

Pass `-JUnitReport <path>` to record each startup guard, including failures.
Without that flag the script stops at the first failure. Azure Pipelines CI for
pull requests targeting `main` and commits to `main` publishes the report even
when a guard fails. Failed guards, missing results, and publication failures
fail the job.

CI also publishes the `Contoso University API Startup Safety` VSTest result
and `backend-startup-tests` bundle for the default-environment case. The test
uses the same PowerShell assertion and the API build from that CI run, without
connecting to SQL or deploying anything. The bundle requires PowerShell 7,
.NET/ASP.NET Core 10 for the API and test host. The full bundle also includes
signed-token and isolated SQL integration checks; see the Dev contract.
To replay it on Windows after downloading it:

```powershell
dotnet vstest .\backend-startup-tests\ContosoUniversity.StartupTests.dll /TestAdapterPath:.\backend-startup-tests
```

Associate the new VSTest result with the CI-only case before configuring
Test Plans on-demand execution. Publishing this result does not mark a
Test Plans point or satisfy hosted acceptance.

## Run only with an isolated synthetic fixture

For x64 LocalDB on an ARM64 Windows machine, publish using `-r win-x64
--self-contained false` and start the DLL with an x64 .NET host. Pass that host
to `startup-guards.ps1 -DotnetPath` when testing this runtime-specific output.

1. Prepare and start a uniquely named private SQL Server LocalDB instance under
   your Windows account. Choose a new database name. Never use a default or
   shared instance or attach an existing data file.
1. Set the process-scoped variable `ConnectionStrings__ContosoUniversityAPIContext`
   to your fixture configuration. It must specify `Server` as `(localdb)\<instance>`,
   name the `Database` explicitly, and use `Integrated Security=True`.
   Instance names may contain letters, digits, hyphens and underscores. No
   configuration file fallback or SQL credentials are accepted. Do not copy
   fixture settings into source, shell history, chat or logs.
1. Run the published backend in the same process environment:

   ```powershell
   $env:ASPNETCORE_ENVIRONMENT = 'Development'
   $env:ASPNETCORE_URLS = 'http://127.0.0.1:0'
   dotnet .\artifacts\backend\ContosoUniversity.API.dll
   ```

`0` lets Kestrel select a free port; use the actual loopback address in its
startup output. Without `ASPNETCORE_URLS`, it binds `http://127.0.0.1:5080`.
Only IPv4 loopback HTTP is supported. If your shell already sets
`DOTNET_ENVIRONMENT`, ensure it does not override `Development`.

Startup preserves the upstream `EnsureCreatedAsync` and synthetic Bogus seed
before the listener starts. It is not a migration mechanism; do not use it on
an existing or customer database. The seed checks for any student before
inserting. A partially initialized fixture should be replaced, not reused.
After testing, stop the app and dispose of only your dedicated fixture.

Once listening, `GET /health/live` does not use SQL. `GET /health/ready`
performs a bounded SQL read of the student table and returns a generic `503`
if that check fails. See the [contract](./docs/contracts/http-v1.md#health).

## CI packaging validation

Successful Azure Pipelines validation publishes `backend-package-validation-<build-id>`
with a flat ZIP of the tested publish output and a `manifest.json` containing
the source commit, build ID, and ZIP SHA-256. The manifest marks the artifact
as ineligible on PR builds; verified mainline candidates are Dev-only. Retrieve
it by the exact successful build ID, not `latest`, and validate the source,
native gates, hashes and allowed environment as described in the Dev contract.
Before writing the manifest, CI compares archive paths and SHA-256 file contents
against the tested publish directory without extraction. It rejects missing,
extra, unsafe, linked, duplicate, altered, or corrupt entries. This does not
authenticate the build or artifact origin, verify approvals or branch checks,
or make the package eligible for deployment.
Unsafe paths include Windows reserved device names and their filename aliases,
including COM and LPT names with superscript 1, 2 or 3, in files or directories.

Run the focused checks with
`python -m unittest discover -s tests -p test_verify_package.py -v`.

## Bounded repository automation

Issue triage may publish one replaceable advisory comment on the triggering
issue, only for trusted human senders. The maintainer-dispatched test improver
runs from `main` and may open one draft PR changing only
`tests/startup-guards.ps1`, after running the existing startup checks. Both
retain read-only agent jobs, threat detection and their existing AI-credit/time
limits. They cannot merge, deploy or update Azure Boards; Boards remains
authoritative for acceptance. The separately dispatched PR-review workflow
remains preview-only while its diff integrity restriction is unresolved.
Native automatic Copilot review is advisory and does not replace required
human approval or Azure Pipelines CI. Only synthetic, non-sensitive repository
context is permitted; never include secrets or customer data. A successful
agent job is not proof of a published comment, a created PR or passing
independent tests: inspect the actual output.

## Rollout blockers

- Only explicit AzureDev may host the read-only authenticated service.
  Production and other shared environments remain blocked. Never use
  Development to host or proxy the unauthenticated local API.
- Real cloud managed-identity, SQL permissions, private-network and frontend
  integration smoke checks remain required before declaring deployment success.
- Merging application source is blocked until independent review and required
  CI checks pass on the protected `main` branch.
