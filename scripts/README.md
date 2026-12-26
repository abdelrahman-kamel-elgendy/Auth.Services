# PowerShell development scripts

Run these scripts from the repository root in PowerShell 5.1 or PowerShell 7+.
They resolve project paths relative to their own location. The API targets
.NET 8 and the solution uses `AuthService.slnx`, which requires .NET SDK 10 or
newer. Local setup and migrations require a reachable SQL Server; the sample
development connection uses Windows LocalDB.

## Quick start

```powershell
.\scripts\setup.ps1
.\scripts\run.ps1
.\scripts\run-dev.ps1
.\scripts\build.ps1
.\scripts\migrate.ps1
```

The API runs at the configured `ASPNETCORE_URLS` address and Swagger is
available at `/swagger` in Development.

## Commands

| Script | Behavior |
| --- | --- |
| `setup.ps1` | Checks the SDK, creates `.env.development` or merges only missing defaults without overwriting existing local values, generates a local RSA key if needed, validates settings, restores/builds, checks SQL connectivity, applies migrations, and verifies the seeded roles. |
| `run.ps1` | Loads and validates `.env.development`, prints API/Swagger URLs, then runs the API. |
| `run-dev.ps1` | Loads and validates `.env.development`, then starts `dotnet watch run`. |
| `build.ps1` | Restores and builds with warnings treated as errors except NU1902, which remains visible as a warning because the current Azure.Identity version is not being upgraded. |
| `migrate.ps1` | Applies pending EF Core migrations to the configured database. |
| `new-migration.ps1 <Name>` | Creates a migration under `AuthService.Infrastructure\Data\Migrations`. |
| `clean.ps1` | Removes known project build outputs and application/script logs. It keeps source, migrations, and local environment files. |
| `generate-jwt-keypair.ps1` | Creates a local-only RSA private PEM and prints its path and key ID, never the key. |
| `health-check.ps1` | Checks the API route, liveness/readiness endpoints, Development Swagger, and SQL connectivity. |
| `Import-Env.ps1 <Path>` | Loads non-empty `KEY=VALUE` settings into the current PowerShell process without printing secret values. |

### Build options

```powershell
.\scripts\build.ps1 -Configuration Release
.\scripts\build.ps1 -Configuration Debug -NoRestore
```

`-NoRestore` assumes packages are already restored. Build warnings are treated
as errors.

### EF Core migrations

```powershell
.\scripts\migrate.ps1
.\scripts\new-migration.ps1 AddUserProfile
```

The scripts use Infrastructure as the migration project and API as the startup
project. They restore the repository-local `dotnet-ef` 8.0.0 tool from
`.config/dotnet-tools.json`, without changing a globally installed EF tool.
To restore it manually:

```powershell
dotnet tool restore --tool-manifest .\.config\dotnet-tools.json
```

Review generated migrations and the model snapshot before committing them.
`setup.ps1` applies checked-in migrations automatically; do not point local
setup at a production database.

### Health check

```powershell
.\scripts\health-check.ps1
.\scripts\health-check.ps1 -BaseUrl http://localhost:5170
```

The script expects `GET /api/auth/register` to return `405 Method Not Allowed`,
then checks `/health/live`, `/health/ready`, Development Swagger, and SQL
connectivity.

## Environment and secrets

The API does not read dotenv files directly. Run and database scripts load
`.env.development` into the child process; Git ignores local environment files.
`setup.ps1` creates the development file from its example and generates a local
RSA key when needed. It does not log key material.

Settings are validated before use, including the key and ID, RabbitMQ
connection, token lifetimes, password policy, and SQL connection string.

## Docker Compose

Copy `.env.compose.example` to `.env.compose`, replace the local passwords, set
`JWT_PRIVATE_KEY_PATH` and `JWT_KEY_ID`, then run:

```powershell
docker compose --env-file .env.compose up --build
```

The Compose stack starts the API, SQL Server, and RabbitMQ and mounts the
private key as a file secret.

## Logging and exit behavior

`Common.ps1` provides strict mode, console/file logging, dotenv loading, command
exit-code handling, and SQL query support. `clean.ps1` removes script logs.
Interactive run scripts stay attached to the terminal and can be stopped with
Ctrl+C.
