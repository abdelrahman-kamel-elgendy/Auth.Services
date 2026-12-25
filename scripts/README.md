# PowerShell development scripts

These scripts automate common local development tasks for Auth Service. Run
them from the repository root in PowerShell 5.1 or PowerShell 7+; every script
resolves project paths relative to its own location. PowerShell execution policy
must permit running local scripts.

The API targets .NET 8. This repository uses `AuthService.slnx`; `setup.ps1`
requires .NET SDK 10 or newer (the CI workflow installs SDK 10) and verifies
the .NET 8 and ASP.NET Core 8 runtimes for running the application. Install
Docker Desktop and start its daemon before running integration tests. Local
setup/migration also needs a reachable SQL Server. The checked-in development
template uses Windows LocalDB; change `ConnectionStrings__DefaultConnection`
in the ignored `.env.development` file for another SQL Server.

## Quick start

```powershell
.\scripts\setup.ps1
.\scripts\run.ps1
.\scripts\run-dev.ps1
.\scripts\build.ps1
.\scripts\test.ps1
.\scripts\test-integration.ps1
.\scripts\migrate.ps1
```

The API runs at the URL configured by `ASPNETCORE_URLS` (the sample is
`http://localhost:5170`) and Swagger is at `/swagger` in Development.

## Commands

| Script | Behavior |
| --- | --- |
| `setup.ps1` | Checks the .NET SDK, creates `.env.development` from the example if needed, generates a local-only RSA key if missing, validates settings, restores and builds with warnings as errors, checks SQL connectivity, applies EF migrations, and verifies `Admin`, `Manager`, and `User` roles. |
| `run.ps1` | Loads and validates `.env.development`, prints API/Swagger URLs, then runs the API. Stop with Ctrl+C. |
| `run-dev.ps1` | Loads and validates `.env.development`, prints URLs, and starts `dotnet watch run` for hot reload. Stop with Ctrl+C. |
| `build.ps1` | Restores and builds the solution with warnings treated as errors. |
| `test.ps1` | Runs every test project in the solution and writes a timestamped TRX report under `TestResults`. |
| `test-integration.ps1` | Requires a running Docker daemon, sets `ASPNETCORE_ENVIRONMENT=Testing`, runs SQL Server and RabbitMQ Testcontainers tests, and collects Cobertura coverage. |
| `migrate.ps1` | Applies pending EF Core migrations to the database configured in `.env.development`. |
| `new-migration.ps1 <Name>` | Creates a migration under `AuthService.Infrastructure\Data\Migrations`. |
| `clean.ps1` | Removes known project `bin`/`obj`, test results, and application/script logs. It does not remove source, migrations, or local environment files. |
| `generate-jwt-keypair.ps1` | Creates a local-only RSA private PEM and prints its path and key ID; it never prints the private key. |
| `health-check.ps1` | Checks the API route, liveness/readiness endpoints, Development Swagger document, and SQL Server connection. |
| `Import-Env.ps1 <Path>` | Loads non-empty `KEY=VALUE` settings into the current PowerShell process without printing secret values. |

### Build options

```powershell
.\scripts\build.ps1 -Configuration Release
.\scripts\build.ps1 -Configuration Debug -NoRestore
```

`-NoRestore` assumes packages are already restored. Any build warning is treated
as an error.

### Tests and coverage

```powershell
.\scripts\test.ps1 -Configuration Release
.\scripts\test-integration.ps1 -Configuration Release
```

`test.ps1` discovers all tests in the solution; currently the integration test
project is the only test project. Integration tests use Testcontainers for SQL Server and RabbitMQ, so no
separate dependency containers or `.env.development` file are needed for
`test-integration.ps1`. TRX files and Cobertura coverage reports are saved to
timestamped subdirectories under `TestResults`. Exit code `0` indicates
success; a nonzero test/build command causes the script to exit with code `1`.

### EF Core migrations

```powershell
.\scripts\migrate.ps1
.\scripts\new-migration.ps1 AddUserProfile
```

The scripts pass the Infrastructure project as the migration project and the
API project as the startup project. `dotnet-ef` 8.x must be installed and
available on `PATH`, matching the projects' EF Core 8 packages:

```powershell
dotnet tool install --global dotnet-ef --version 8.*
```

The scripts check the tool's major version before applying or creating a
migration. Review and commit the generated migration and model snapshot.
`setup.ps1` applies existing migrations automatically; do not point local
setup at a production database.

### Health check

```powershell
.\scripts\health-check.ps1
.\scripts\health-check.ps1 -BaseUrl http://localhost:5170
```

The API check expects `GET /api/auth/register` to return `405 Method Not
Allowed`, then verifies `/health/live` and `/health/ready`. Swagger must be
enabled in the selected environment (Development). Database connectivity is
also checked independently with `SELECT 1`.

## Environment and secrets

The API does not load dotenv files itself. `run.ps1`, `run-dev.ps1`, database
scripts, and `health-check.ps1` load `.env.development` into the child
process's environment before invoking commands. `.env.development` is ignored
by Git. `setup.ps1` copies `.env.development.example` if needed and creates a
local RSA private key only when the configured PEM file is missing. It never
logs key material.

The scripts validate the settings required by `AuthServiceSettings`, including
the RSA private key and ID, RabbitMQ connection, positive token lifetimes,
password policy values, and the SQL connection string. `.env.integration`
names the integration environment;
the test factory supplies its disposable SQL connection and dedicated test
JWT settings and bypasses RabbitMQ in the API host.

To create a local RSA signing key:

```powershell
.\scripts\generate-jwt-keypair.ps1
```

The output includes the private-key file path and key ID, not the private key
contents. Keep the PEM file outside source control.

## Docker Compose

Copy `.env.compose.example` to `.env.compose`, replace the required local
passwords, set `JWT_PRIVATE_KEY_PATH` to the generated PEM path and
`JWT_KEY_ID` to the generated ID printed by `generate-jwt-keypair.ps1`.
Then run `docker compose --env-file .env.compose up --build` from the
repository root. The Compose stack supplies SQL Server and RabbitMQ and mounts
the private key as a file secret.

## Logging and exit behavior

The shared `Common.ps1` helper provides strict mode, colored timestamped
console output, process-local dotenv loading, native command exit-code
handling, SQL query support, and test result summaries. Script activity is
logged under the repository `logs` directory; `clean.ps1` removes those logs.
Interactive run scripts remain attached to the terminal and can be stopped
with Ctrl+C.
