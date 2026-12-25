# Auth Service

![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4)
![Application type](https://img.shields.io/badge/application-ASP.NET%20Core%20API-512BD4)

An ASP.NET Core Web API starter for account registration, password authentication,
JWT access tokens, and refresh-token rotation. It uses ASP.NET Core Identity and
Entity Framework Core with SQL Server.

> **Project status:** Auth Service is a .NET 8 authentication API with RS256
> signing, a SQL Server/RabbitMQ outbox, health checks, and a local Docker
> Compose stack. Production still requires a real `IEmailSender`, external
> secret management, and operational controls. No project license is declared.

## Contents

- [Overview](#overview)
- [Screenshots](#screenshots)
- [Architecture](#architecture)
- [Technology stack](#technology-stack)
- [Repository structure](#repository-structure)
- [Requirements](#requirements)
- [Installation and first run](#installation-and-first-run)
- [Configuration and environment variables](#configuration-and-environment-variables)
- [Environment configuration reference](docs/environment-variables.md)
- [Local development](#local-development)
- [API reference](#api-reference)
- [Database](#database)
- [Security](#security)
- [Testing and quality](#testing-and-quality)
- [CI/CD and releases](#cicd-and-releases)
- [Deployment and operations](#deployment-and-operations)
- [Monitoring and observability](#monitoring-and-observability)
- [Performance and scaling](#performance-and-scaling)
- [Maintenance](#maintenance)
- [Contributing](#contributing)
- [FAQ and troubleshooting](#faq-and-troubleshooting)
- [Roadmap and current limitations](#roadmap-and-current-limitations)
- [License](#license)
- [Support and vulnerability reports](#support-and-vulnerability-reports)
- [Appendix: useful commands and glossary](#appendix-useful-commands-and-glossary)

## Overview

### Purpose

Auth Service provides a centralized HTTP API for basic identity operations. It
is intended as a starting point for applications that need user accounts,
credential verification, role claims, signed bearer tokens, and revocable
sessions represented by refresh tokens.

### Problem it addresses

Applications often need a common place to manage credentials and establish
authenticated requests. This project brings account handling and token issuance
into one ASP.NET Core service backed by Identity and SQL Server, rather than
requiring each client to implement those operations itself.

### Key capabilities

- Register a user and assign the default `User` role.
- Verify email/password credentials and issue a signed JWT and refresh token.
- Rotate a refresh token and revoke the token it replaces.
- Revoke a refresh token at logout.
- Change or reset a password and revoke refresh sessions.
- Require email confirmation before login; confirm or resend email instructions.
- Provide forgot/reset-password flows that do not disclose account existence.
- Return the authenticated user's profile and log out refresh sessions on all
  devices.
- Allow administrators to block/unblock accounts and manage roles.
- Optionally seed the first administrator from environment-provided secrets.
- Validate request DTOs with data annotations and a birth-date validator.
- Apply configured IP-based in-memory rate limits.
- Sign access tokens with RS256 and publish public signing keys as JWKS.
- Persist user-registration events in a SQL outbox and publish them to RabbitMQ.
- Expose process-liveness and SQL Server/RabbitMQ readiness checks.
- Add security response headers, structured request logging, and exception
  handling middleware.
- Browse the API with Swagger UI in the Development environment.

### Intended users and use cases

- Developers evaluating or extending an ASP.NET Core identity API foundation.
- Internal applications that need a small authentication service prototype.
- Teams learning how Identity, EF Core, JWT bearer authentication, and refresh
  token persistence fit together.

The service is an API, not a web application: it has no frontend, user-facing
screens, social sign-in, federation, or client SDK.

## Screenshots

There are no screenshot assets in the repository. The API's interactive
documentation is Swagger UI at `/swagger` when the service is running in
Development.

> **Screenshot placeholder:** Add a reviewed Swagger UI image here when a
> screenshot asset is available.

## Architecture

### High-level view

```mermaid
flowchart LR
    Client["API client"]
    subgraph API["AuthService.API — ASP.NET Core 8"]
        Pipeline["HTTP pipeline<br/>forwarded headers · security headers<br/>rate limiting · exception handling · logging"]
        Controller["AuthController"]
        Identity["ASP.NET Core Identity"]
        JwtContract["IJwtService"]
        Pipeline --> Controller
        Controller --> Identity
        Controller --> JwtContract
    end
    subgraph Infra["AuthService.Infrastructure"]
        DbContext["ApplicationDbContext<br/>EF Core SQL Server provider"]
        JwtImpl["JwtService<br/>RS256 JWT and refresh-token creation"]
        Outbox["OutboxPublisher<br/>RabbitMQ confirms and retries"]
    end
    Core["AuthService.Core<br/>entities · DTOs · validation · interface"]
    Sql["SQL Server"]
    Rabbit["RabbitMQ"]

    Client -->|"HTTP / JSON"| Pipeline
    Controller --> DbContext
    Identity --> DbContext
    JwtContract -. "implemented by" .-> JwtImpl
    JwtImpl --> Identity
    DbContext --> Sql
    DbContext --> Outbox
    Outbox --> Rabbit
    API -. "uses" .-> Core
    Infra -. "depends on" .-> Core
```

### Components

| Component | Responsibility |
| --- | --- |
| `AuthService.API` | HTTP routes, dependency injection, authentication configuration, Swagger, middleware, startup role seeding, and application configuration. |
| `AuthService.Core` | Identity entities, request/response DTOs, validation, and the `IJwtService` abstraction. |
| `AuthService.Infrastructure` | EF Core mapping, RS256 key/JWKS material, JWT service, dependency health checks, and the outbox publisher. |
| SQL Server | Stores Identity data, user contact/address records, refresh-token records, and pending outbox events. |
| RabbitMQ | Receives confirmed `UserRegistered` events published from the SQL outbox. |

The API references Core and Infrastructure. Infrastructure references Core.
Core has no project references. ASP.NET Core's built-in dependency injection
registers the JWT implementation as a scoped service.

### Request and token flows

```mermaid
sequenceDiagram
    actor Client
    participant API as AuthService.API
    participant Identity as ASP.NET Core Identity
    participant JWT as JwtService
    participant DB as SQL Server / EF Core

    Client->>API: POST /api/auth/register
    API->>Identity: Create user with password
    Identity->>DB: Persist user and password hash
    API->>Identity: Assign User role
    API-->>Client: 200 registration result

    Client->>API: POST /api/auth/login
    API->>Identity: Find user and check password
    API->>JWT: Generate access and refresh tokens
    JWT->>Identity: Read user roles for JWT claims
    API->>DB: Persist refresh-token record
    API-->>Client: 200 access token + refresh token

    Client->>API: POST /api/auth/refresh-token
    API->>DB: Hash and find refresh token, atomically revoke it and persist replacement
    API-->>Client: 200 replacement token pair
```

### Design and operational considerations

- **Layered separation:** HTTP concerns, domain-facing types, and persistence /
  token implementation are in separate projects.
- **Dependency injection:** Controller dependencies and the JWT service are
  supplied by ASP.NET Core DI.
- **Middleware pipeline:** Forwarded headers, exception handling, response
  security headers, Serilog request logging, rate limiting, authentication, and
  authorization are registered in `Program.cs`.
- **Trusted client addresses:** Forwarded headers are processed first and only
  accepted from IP addresses configured in `ForwardedHeaders:KnownProxies`.
  Rate limits use the resulting connection IP, never arbitrary client headers.
- **Consistent errors:** Controller, authentication, validation, and rate-limit
  errors use the same `success` / `data` / `message` response shape.
- **Stateless access tokens, stateful refresh tokens:** JWTs are validated
  locally; refresh tokens are looked up and rotated in SQL Server.
- **Scale-out limitation:** Built-in IP rate-limit counters use in-memory storage, so
  they are per process and are not shared across replicas. Refresh-token state
  is in SQL Server and can be shared if all instances use the same database and
  token configuration.
- **Security boundary:** Clients must use HTTPS outside isolated development.
  Configure trusted proxy forwarding deliberately; do not trust arbitrary
  forwarded headers from untrusted internet clients.

## Technology stack

| Area | Technology currently present |
| --- | --- |
| Backend / API | .NET 8, ASP.NET Core Web API |
| Identity | ASP.NET Core Identity, Identity EF Core stores |
| Authentication | RS256 JWT bearer authentication, public JWKS endpoint, `System.IdentityModel.Tokens.Jwt` |
| Data access | Entity Framework Core 8 |
| Database provider | SQL Server; LocalDB is the checked-in development default |
| API documentation | Swashbuckle / Swagger UI |
| Rate limiting | ASP.NET Core fixed-window limiter with in-memory counters |
| Event delivery | RabbitMQ.Client with a transactional SQL outbox, publisher confirms, and retries |
| Health | `/health/live` process check and `/health/ready` SQL Server/RabbitMQ checks |
| Logging | Serilog ASP.NET Core, console sink, rolling file sink |
| Frontend | None |
| Infrastructure as code | None found |
| Containers / orchestration | Multi-stage Dockerfile and local SQL Server/RabbitMQ/API Compose stack; no Kubernetes manifests |
| CI/CD | GitHub Actions integration-test workflow |
| Tests | xUnit integration tests with `WebApplicationFactory` and SQL Server Testcontainers |
| Metrics / tracing | No metrics or distributed tracing provider configured |
| External integrations | SQL Server and RabbitMQ are required outside Testing; development email links are logged with tokens redacted; no production mail transport, OAuth provider, or webhook integration is included |

Package versions are declared in the three project files. The projects target
`net8.0`.

## Repository structure

```text
.
├── .env.example
├── .env.development.example
├── .env.staging.example
├── .env.production.example
├── .env.compose.example
├── .dockerignore
├── Dockerfile
├── docker-compose.yml
├── .gitignore
├── README.md
├── AuthService.slnx
├── docs/
│   └── environment-variables.md
├── scripts/
│   ├── README.md
│   ├── Common.ps1
│   ├── Import-Env.ps1
│   ├── setup.ps1
│   ├── run.ps1
│   ├── run-dev.ps1
│   ├── build.ps1
│   ├── test.ps1
│   ├── test-integration.ps1
│   ├── migrate.ps1
│   ├── new-migration.ps1
│   ├── clean.ps1
│   ├── generate-jwt-keypair.ps1
│   └── health-check.ps1
├── AuthService.API/
│   ├── AuthService.API.csproj
│   ├── Program.cs
│   ├── AuthService.API.http
│   ├── appsettings.json
│   ├── appsettings.Development.json
│   ├── Properties/
│   │   └── launchSettings.json
│   ├── Controllers/
│   │   └── AuthController.cs
│   ├── Middleware/
│   │   ├── ExceptionHandlingMiddleware.cs
│   │   └── SecurityHeadersMiddleware.cs
│   └── Models/
│       └── ApiResponse.cs
├── AuthService.Core/
│   ├── AuthService.Core.csproj
│   ├── DTOs/
│   │   ├── AuthResponse.cs
│   │   ├── ChangePasswordRequest.cs
│   │   ├── ForgotPasswordRequest.cs
│   │   ├── LoginRequest.cs
│   │   ├── RefreshTokenRequest.cs
│   │   ├── RegisterRequest.cs
│   │   └── ResetPasswordRequest.cs
│   ├── Entities/
│   │   ├── ApplicationRole.cs
│   │   ├── ApplicationUser.cs
│   │   ├── RefreshToken.cs
│   ├── Interfaces/
│   │   └── IJwtService.cs
│   └── Validators/
│       └── DateValidator.cs
├── AuthService.Infrastructure/
│   ├── AuthService.Infrastructure.csproj
│   ├── Configuration/
│   │   └── AuthServiceSettings.cs
│   ├── Data/
│   │   ├── Migrations/
│   │   │   ├── 20261020112409_InitialCreate.cs
│   │   │   ├── 20261225214600_HashRefreshTokens.cs
│   │   │   ├── 20261225230000_AddOutboxMessages.cs
│   │   │   ├── 20261225231000_RemoveNormalizedUsername.cs
│   │   │   ├── 20261225232000_RemoveUserContactTables.cs
│   │   │   └── ApplicationDbContextModelSnapshot.cs
│   │   └── ApplicationDbContext.cs
│   └── Services/
│       └── JwtService.cs
└── tests/
    └── AuthService.IntegrationTests/
        ├── Auth/
        ├── Authorization/
        ├── Database/
        ├── Helpers/
        ├── Infrastructure/
        ├── Middleware/
        ├── Security/
        └── Validation/
```

### Important files

- `AuthService.slnx` lists the API, Core, Infrastructure, and integration test projects.
- `AuthService.API/Program.cs` configures services and middleware, applies EF
  Core migrations at startup, and seeds the default roles.
- `AuthService.API/Controllers/AuthController.cs` implements authentication,
  email, password-recovery, current-user, and session routes.
- `AuthService.API/Controllers/AdminUsersController.cs` implements
  Admin-authorized account blocking and role management.
- `AuthService.API/appsettings.json` and `appsettings.Development.json` are
  intentionally empty; runtime configuration comes from environment variables
  and development user secrets.
- `AuthService.API/Properties/launchSettings.json` defines Development launch
  profiles. Bind addresses and ports come from `ASPNETCORE_URLS`.
- `AuthService.API/AuthService.API.http` contains sample requests for health,
  JWKS, login, current-user, refresh, and logout endpoints.
- `AuthService.Infrastructure/Data/ApplicationDbContext.cs` maps Identity and
  application entities to database tables.
- `AuthService.Infrastructure/Services/JwtService.cs` creates JWTs and random
  refresh-token values.
- `AuthService.Infrastructure/Configuration/AuthServiceSettings.cs` validates
  required runtime settings before the application starts.
- `docs/environment-variables.md` documents supported settings, unused generic
  template names, secret handling, and environment separation.
- `scripts/` contains shared PowerShell helpers and commands for setup,
  running, building, testing, migrations, cleanup, and health checks. See
  [scripts/README.md](scripts/README.md).
- `.gitignore` excludes build output, local settings, logs, and database files;
  EF Core migration source is kept in version control.

The `bin/`, `obj/`, and runtime `logs/` directories may appear locally but are
generated artifacts and are not part of the source layout.

## Requirements

### Required

- .NET SDK 10 or newer for the `AuthService.slnx` solution, and .NET 8 plus
  ASP.NET Core 8 runtimes to run the application.
- SQL Server accessible to the API. The checked-in default uses SQL Server
  LocalDB and is intended for Windows development.
- Network access to restore NuGet packages on first build.

### Recommended for development

- Visual Studio, Visual Studio Code with C# tooling, or another .NET-capable
  editor.
- `dotnet-ef` 8.x for authoring EF Core migrations (not required merely to run
  the API if migrations have already been added to the project).
- A SQL client for examining the database.
- Docker Desktop or a compatible Docker daemon for integration tests.

There is no frontend toolchain, JavaScript package manager, Python runtime,
or Kubernetes requirement for the current source.

## Installation and first run

### 1. Automated setup

Run from the repository root:

Run the repository setup script from PowerShell:

```powershell
.\scripts\setup.ps1
```

It verifies the SDK, creates local configuration as needed, builds with
warnings as errors, checks SQL Server access, applies migrations, and verifies
the seeded roles. See [scripts/README.md](scripts/README.md) for prerequisites
and individual commands.

### 2. Configure secrets and database access

`setup.ps1` copies the development template and generates a local-only RSA
private key if it is missing. Configure RabbitMQ and SQL Server as well; the
Compose quick start below provides local dependencies.

See [Environment and Configuration Strategy](docs/environment-variables.md)
for all settings and secure staging/production configuration guidance.

### 3. Create and apply the database schema

The initial migration, `20261020112409_InitialCreate`, creates the Identity and
application tables. Subsequent migrations hash refresh tokens and add the
`OutboxMessages` table. `Program.cs` calls `MigrateAsync()` during startup and then
seeds the `Admin`, `User`, and `Manager` roles. Migration failures are logged
and stop application startup. The follow-up migration hashes existing refresh
tokens and adds a unique index.

To apply it to another configured database, or to apply a new migration:

```powershell
dotnet ef database update `
  --project .\AuthService.Infrastructure\AuthService.Infrastructure.csproj `
  --startup-project .\AuthService.API\AuthService.API.csproj
```

To create a later schema migration, use the same project/startup-project
arguments with `dotnet ef migrations add <MigrationName> --output-dir
Data\Migrations`. Review and commit the migration and model snapshot.

For production, prefer reviewed migration scripts or a controlled deployment
step instead of applying schema changes implicitly during application startup.

### 4. Run the API

```powershell
.\scripts\run.ps1
```

The development template binds to `http://localhost:5170`. The script imports and validates `.env.development` before starting. In
Development, open
[http://localhost:5170/swagger](http://localhost:5170/swagger).

### 5. Verify startup

```powershell
.\scripts\health-check.ps1
```

Swagger returning HTTP 200 verifies the HTTP application is responding. Also
check the console and `AuthService.API/logs/` for database migration errors;
database-backed features require a valid schema and connection.

### Setup flow

```mermaid
flowchart TD
    SDK["Install supported .NET SDK and .NET 8 runtime"] --> Setup["scripts/setup.ps1"]
    Setup --> Config["Create local environment settings"]
    Config --> Sql["Verify SQL connectivity"]
    Sql --> Migration["Apply EF migrations and verify roles"]
    Migration --> Run["scripts/run.ps1 or scripts/run-dev.ps1"]
    Run --> Verify["scripts/health-check.ps1"]
```

## Configuration and environment variables

ASP.NET Core reads process environment variables and uses double underscores
(`__`) to represent nested configuration. A dotenv file is not read
automatically. The complete list of supported variables, types, examples,
security levels, unused generic template values, and recommendations is in
[docs/environment-variables.md](docs/environment-variables.md).

Setup and run scripts load the ignored local environment file automatically:

```powershell
.\scripts\setup.ps1
.\scripts\run.ps1
```

Use .NET User Secrets for local-only secret storage where practical. Staging
and production secrets must come from the hosting platform's secret manager.

### Rate-limit configuration

The environment examples enable endpoint rate limiting, return HTTP `429` when
limited, and define:

| Rule | Limit |
| --- | --- |
| All endpoints | 60 requests per minute per client IP |
| Registration, login, forgot password, and confirmation resend | 5 requests per minute per client IP |

The counters use in-memory storage and reset when the process restarts. Limits
are not coordinated across multiple replicas.

### Feature flags and runtime settings

One environment-controlled feature flag is implemented:
`Features__RegistrationEnabled`. Setting it to `false` makes registration
return `404`. There is no general-purpose feature-flag system.

## Local development

### Workflow

1. Start SQL Server and RabbitMQ; Docker Compose can run both locally.
2. Ensure a tracked EF migration exists and apply it.
3. Import `.env.development.example`, generate an RSA key pair, and set
   `Email__PublicBaseUrl` to the public origin used for generated links.
4. Run `dotnet watch --no-launch-profile --project .\AuthService.API\AuthService.API.csproj`.
5. Use Swagger UI or an HTTP client to exercise `/api/auth` routes.
6. Run `dotnet build .\AuthService.slnx` after changes.

`dotnet watch` enables .NET hot reload where supported by the edited code. No
custom watch configuration is included.

### Debugging

- Set `ASPNETCORE_ENVIRONMENT=Development` for the Development launch profile.
- Use the debugger's ASP.NET Core launch configuration to attach to
  `AuthService.API`.
- Inspect console output and, when `Logging__FilePath` is set, rolling files
  under the configured log path (the development template writes to
  `AuthService.API/logs/auth-service-*.log`).
-   Check the SQL Server connection and migration state separately from the HTTP
  process; startup applies migrations and stops if they fail.
- Swagger is registered only in Development.

### Configuration precedence

ASP.NET Core's default Development configuration loads User Secrets for the API
project, and process environment variables override them. `.env` files require
the included PowerShell importer. Do not store credentials in committed JSON
settings.

## API reference

Base route: `/api/auth`. JSON is used for request and response bodies. The
controller has `[ApiController]`, so invalid annotated DTOs are rejected by
ASP.NET Core model validation before the action executes.

### Authentication and authorization

- Public routes include registration, login, refresh, logout, email confirmation,
  resend confirmation, forgot password, and reset password.
- `GET /api/auth/me`, logout-all, and change-password require
  `Authorization: Bearer <access-token>`.
- User-management routes under `/api/admin/users` require the `Admin` role.
- Access tokens are RS256 JWTs with a `kid`, subject, email, username, `userId`,
  token ID, Identity role claims, and a hashed Identity security-stamp claim.
- Public RSA key discovery is available at `/.well-known/jwks.json`.
- Block/unblock, role changes, password changes/resets, and logout-all update
  session state so old access tokens are rejected immediately.
- Identity is configured to require unique email and uses one configured
  password policy for registration and password changes. Failed password
  attempts enable account lockout.
- Email confirmation is mandatory for login. Set `Email__PublicBaseUrl` to a
  trusted public origin; request Host headers are not used to build email links.
- The development sender logs email links with the token redacted. No production
  mail transport is included.

### Endpoints

| Method | Path | Auth | Purpose |
| --- | --- | --- | --- |
| `POST` | `/api/auth/register` | Public | Create a user and assign the `User` role. |
| `POST` | `/api/auth/login` | Public | Check credentials and issue access and refresh tokens. |
| `POST` | `/api/auth/refresh-token` | Public | Rotate a refresh token; only the refresh token is required. |
| `POST` | `/api/auth/logout` | Public | Revoke the refresh token supplied in a JSON object. |
| `GET` | `/api/auth/confirm-email` | Public | Confirm email using the user ID and encoded Identity token in the query. |
| `POST` | `/api/auth/resend-confirmation` | Public | Resend confirmation instructions without disclosing account state. |
| `POST` | `/api/auth/forgot-password` | Public | Request a reset link with a non-enumerating response. |
| `POST` | `/api/auth/reset-password` | Public | Reset a password using the user ID and encoded Identity token. |
| `GET` | `/api/auth/me` | Bearer JWT | Return the current user's profile and roles. |
| `POST` | `/api/auth/logout-all` | Bearer JWT | Revoke all of the user's outstanding refresh tokens. |
| `POST` | `/api/auth/change-password` | Bearer JWT | Change the authenticated user's password. |
| `POST` | `/api/admin/users/{userId}/block` | Admin role | Block an account and revoke its refresh tokens. |
| `POST` | `/api/admin/users/{userId}/unblock` | Admin role | Unblock an account. |
| `PUT` | `/api/admin/users/{userId}/roles` | Admin role | Replace an account's roles; last-admin removal is rejected. |
| `GET` | `/.well-known/jwks.json` | Public | Publish the RSA public signing key set. |
| `GET` | `/health/live` | Public | Report process liveness without dependency checks. |
| `GET` | `/health/ready` | Public | Check SQL Server and RabbitMQ readiness. |

### Register

```http
POST /api/auth/register
Content-Type: application/json
```

```json
{
  "firstName": "Ada",
  "lastName": "Lovelace",
  "username": "ada",
  "email": "ada@example.com",
  "password": "StrongPass1!",
  "confirmPassword": "StrongPass1!"
}
```

`middleName` and `profileURL` are copied to the new user. User creation and
default-role assignment are committed together, so a role-assignment failure
does not leave a partial account. Birth dates in the future are rejected.
New accounts are unconfirmed and a confirmation link is sent through
`IEmailSender`; login remains unavailable until confirmation.
If sending fails, registration returns HTTP 503 but retains the account so the
user can request another confirmation email. A successful action returns
HTTP 200:

```json
{
  "message": "User registered successfully",
  "userId": "00000000-0000-0000-0000-000000000000"
}
```

### Login

```http
POST /api/auth/login
Content-Type: application/json
```

```json
{
  "email": "ada@example.com",
  "password": "StrongPass1!"
}
```

Success returns HTTP 200 with this shape:

```json
{
  "userId": "00000000-0000-0000-0000-000000000000",
  "userName": "ada",
  "email": "ada@example.com",
  "roles": ["User"],
  "accessToken": "<signed-jwt>",
  "refreshToken": "<opaque-random-token>",
  "expiresAt": "2026-10-20T11:15:00Z"
}
```

The expiry timestamp and JWT lifetime both use
`Jwt:AccessTokenExpirationMinutes`.

### Refresh

Send the current refresh token; an access token is not required:

```http
POST /api/auth/refresh-token
Content-Type: application/json
```

```json
{
  "refreshToken": "<current-refresh-token>"
}
```

Success returns:

```json
{
  "accessToken": "<replacement-signed-jwt>",
  "refreshToken": "<replacement-opaque-token>",
  "expiresAt": "2026-10-20T11:15:00Z"
}
```

Refresh tokens are stored as SHA-256 hashes. Rotation conditionally revokes the
old token and saves its replacement in one transaction, with
`ReplacedByTokenId` pointing from the old row to the replacement. Reuse of a
rotated token revokes all outstanding refresh tokens for that user.

### Logout

```http
POST /api/auth/logout
Content-Type: application/json
```

```json
{
  "refreshToken": "<refresh-token>"
}
```

Logout revokes a matching non-expired token and does not require an access
token.

### Email and password recovery

Forgot-password and confirmation-resend requests return the same success
message whether or not an eligible account exists. Confirmation links use
`Email__PublicBaseUrl` and contain URL-safe encoded Identity tokens. Reset a
password by posting `userId`, the encoded `token`, `password`, and
`confirmPassword` to `/api/auth/reset-password`; successful reset revokes all
refresh sessions and invalidates existing access tokens.

### Current user and all-device logout

`GET /api/auth/me` returns the signed-in user's profile and current roles.
`POST /api/auth/logout-all` revokes every refresh token and invalidates all
issued access tokens for that user. It requires a bearer token.

### Administrator user management

Administrators can block or unblock a user with the corresponding `POST`
routes, and replace roles with `PUT /api/admin/users/{userId}/roles`, using
`{"roles":["Manager"]}`. Blocking and role changes revoke refresh sessions and
invalidate old access tokens. The service rejects removal or blocking of the
last administrator and prevents an administrator from blocking their own
account.

### Change password

```http
POST /api/auth/change-password
Authorization: Bearer <access-token>
Content-Type: application/json
```

```json
{
  "currentPassword": "StrongPass1!",
  "password": "NewStrongPass2!",
  "confirmPassword": "NewStrongPass2!"
}
```

### Error responses and status codes

Action, authentication, rate-limit, and validation failures use the common
`success` / `data` / `message` response envelope. Validation details are in
`validationErrors`; Identity operation details are in `errors`.

| Status | Meaning in current routes |
| --- | --- |
| `200` | Operation succeeded. |
| `400` | Invalid DTO or rejected Identity operation, such as weak password. |
| `401` | Invalid credentials, invalid/expired token, blocked account, or missing authorization. |
| `404` | Route unavailable or requested user was not found. |
| `409` | Operation would remove or block the last administrator. |
| `429` | Configured rate limit exceeded. |
| `503` | Registration succeeded, but confirmation-email delivery failed. |
| `500` | Unexpected controller failure; the database may also be unavailable. |

No webhooks are implemented.

## Database

### Provider and schema

The configured provider is SQL Server. `ApplicationDbContext` inherits from
`IdentityDbContext<ApplicationUser, ApplicationRole, Guid>`, uses GUID identity
keys, and maps Identity tables to these explicit names:

| Table | Entity / purpose |
| --- | --- |
| `Users` | `ApplicationUser` plus ASP.NET Core Identity user fields. |
| `Roles` | `ApplicationRole` plus Identity role fields. |
| `UserRoles` | User-to-role assignments. |
| `UserClaims` | Identity user claims. |
| `UserLogins` | External login records; no external login flow is implemented. |
| `RoleClaims` | Role claims. |
| `UserTokens` | Identity user tokens. |
| `RefreshTokens` | Hashed refresh-token value, expiry, issue/revocation metadata, and owner. |
| `OutboxMessages` | User-registration event payloads, publication state, retry schedule, and claim lock. |

### Relationships and indexes

- A user has many refresh-token records, with cascading delete behavior.
- Identity configures its standard primary and identity indexes, including
  normalized user and role lookup indexes.
- The application context defines primary keys and selected string lengths for
  application-owned tables.
- Refresh-token hashes have a unique index for lookup and collision protection.

### Migrations and initialization

The initial, refresh-token hashing, outbox, and cleanup migrations are checked
in. The cleanup migrations drop `Roles.NormalizedUsername` and the
`UserPhones`/`UserAddresses` tables. Applying them permanently deletes any
values stored in that column and any records in those tables; export or migrate
needed data before deploying them. Startup invokes `MigrateAsync()` and then
seeds the `Admin`, `User`, and `Manager`
roles. When all `BootstrapAdmin__Email`, `BootstrapAdmin__Username`, and
`BootstrapAdmin__Password` values are configured, startup creates a confirmed
Admin account only if no Admin already exists. A migration or seed failure is
logged without credentials and stops startup.

See [Create and apply the database schema](#3-create-and-apply-the-database-schema)
for database update commands.

### Backup and recovery

No backup automation, retention schedule, or recovery scripts are included.
For a production SQL Server deployment:

1. Configure SQL Server full/differential/log backups according to the service's
   recovery point and recovery time objectives.
2. Encrypt and access-control backup storage independently from the application.
3. Document retention and deletion requirements for personal data.
4. Regularly restore backups into an isolated environment and verify the
   restored schema and application data.
5. Test migration rollback/forward procedures before production schema changes.

## Security

### Implemented controls

- ASP.NET Core Identity password hashing and user management.
- JWT validation of issuer, audience, lifetime, signing key, and bearer scheme
  for authenticated routes.
- RS256 JWT signing with a configured private PEM key, `kid` header, and
  public-key discovery at `/.well-known/jwks.json`.
- Cryptographically random 32-byte refresh-token values.
- SHA-256 refresh-token hashes at rest, unique token hashes, transactional
  rotation, replay detection, and session revocation after password changes.
- Refresh-token expiry and revocation checks during refresh/logout.
- Account lockout after five failed password attempts.
- Configurable request rate limiting.
- Security response headers including `X-Content-Type-Options`,
  `X-Frame-Options`, `Referrer-Policy`, and `Permissions-Policy`.
- HSTS on non-Development HTTPS requests.
- Generic login failure responses use the same message for unknown users,
  wrong passwords, and locked accounts.
- Email confirmation is mandatory for login; forgot-password and resend
  responses do not disclose whether an account exists.
- A hashed Identity security-stamp claim invalidates access JWTs after password
  changes/resets, logout-all, account blocking, or role changes.

### Production security checklist

- Supply an RSA private-key PEM file and matching key ID through a secret mount
  or secret manager; no private key is committed in `appsettings.json` or source.
- Enforce HTTPS at the edge and application. Configure trusted forwarded
  headers only for known reverse proxies.
- Use least-privilege SQL credentials, encrypted transport, restricted network
  access, backups, and audited access.
- Use RabbitMQ TLS for remote brokers and ensure the broker certificate is
  trusted and matches `RabbitMQ__Host`.
- Configure each trusted forwarded-header proxy explicitly. Untrusted
  `X-Forwarded-*` values are ignored.
- Do not expose development error details, Swagger, or sensitive logs publicly.
- Authentication logs may contain email addresses. Never add passwords,
  refresh tokens, access tokens, email-action tokens, or signing keys to logs.
- The included development email sender logs links only after redacting the
  token query parameter. Production must provide an `IEmailSender`; no mail
  transport is bundled.
- Configure an appropriate CSP for every deployed surface and test it with the
  actual Swagger/static content served in Development.
- Configure `/health/live` and `/health/ready` probes; readiness checks SQL
  Server and RabbitMQ.
- Add security tests, dependency vulnerability scanning, and a documented
  response process.

This repository has no formal encryption-at-rest configuration; database,
backup, and disk encryption must be configured in the chosen SQL Server hosting
environment. Passwords are managed by Identity rather than stored in plaintext.

The API requires an RSA private key of at least 2048 bits at startup. The
refresh flow uses opaque hashed tokens and does not rely on an access-token JWT.
Registration events are stored with the user transaction and delivered to
RabbitMQ at least once; downstream consumers should be idempotent. The built-in
rate limiter is process-local; use a gateway or distributed limiter if rate
limits must be consistent across replicas.
Production email delivery is an integration responsibility: implement and
register an `IEmailSender`. The default non-Development sender intentionally
fails rather than logging live links.

### Vulnerability reporting

Do not publish exploit details or secrets in public issues. If GitHub private
vulnerability reporting is enabled for the repository, use that channel.
Otherwise contact the repository maintainers privately before public
disclosure. No dedicated security contact is defined in this repository.

## Testing and quality

`tests/AuthService.IntegrationTests` exercises the ASP.NET Core pipeline and
SQL Server persistence using xUnit, `WebApplicationFactory`, and a disposable
SQL Server Testcontainer. The outbox publisher test also uses a RabbitMQ
Testcontainer. The shared fixture applies EF migrations, seeds the
`User`, `Manager`, and `Admin` roles, then resets application tables between
tests with Respawn. Tests are serialized against the shared container.

Available baseline validation:

```powershell
dotnet restore .\AuthService.slnx
dotnet build .\AuthService.slnx --no-restore
dotnet test .\tests\AuthService.IntegrationTests\AuthService.IntegrationTests.csproj
```

Docker Desktop or another Docker-compatible daemon must be running for the
integration test command. The tests boot SQL Server and RabbitMQ automatically;
no local dependency installation or manual database setup is required. A test-only JWT key
and reduced logging levels are configured by the test factory and
`tests/AuthService.IntegrationTests/appsettings.Test.json`. Never reuse that
key outside test runs. `.env.integration` documents the test environment name;
it does not contain credentials and is not loaded by the application.

Coverage includes registration/email confirmation, password recovery and
validation, login/lockout, JWT claims/signature/lifetime/session invalidation,
refresh rotation/replay/concurrency/expiry, logout-all, password changes,
administrator block/role management, bootstrap-admin seeding, migrations,
Identity and refresh-token persistence, cascade deletes, security headers,
exception handling, and rate limiting. Role-gated probe endpoints are used
only to exercise authorization policies in integration tests.

Tests use unique Bogus-backed identities and a Respawn database reset. They
share one SQL Server container per test collection and run sequentially to
avoid reset races. CI runs this suite on a GitHub-hosted Linux runner, where Docker is available,
and uploads the TRX test report even on failure.

## CI/CD and releases

The GitHub Actions integration pipeline is defined in
`.github/workflows/integration-tests.yml`. There is no release automation or
versioning policy.

### Recommended pipeline stages

1. Restore packages and compile the solution.
2. Run unit and integration tests against an ephemeral database.
3. Scan dependencies and publish test/coverage artifacts.
4. Build a versioned, immutable deployment artifact.
5. Apply reviewed database migration scripts in a controlled stage.
6. Deploy to staging, run smoke tests, then require approval for production.
7. Monitor health and errors; roll back the application artifact if needed.

No release tags or semantic-versioning convention are currently defined. Establish
a versioning policy before publishing packages or client integrations. For
database rollback, prefer a tested forward-fix unless a migration is explicitly
reversible and data-safe.

## Deployment and operations

### Current deployment support

The repository contains a standard ASP.NET Core project, local launch profiles,
a Dockerfile, and a local Docker Compose stack. It contains no Kubernetes manifests,
Terraform/Bicep templates, cloud-specific deployment configuration, or staging
environment definition.

### Local

Use SQL Server LocalDB on Windows or a separately managed SQL Server instance.
Configure settings, ensure migrations exist and are applied, then:

```powershell
.\scripts\Import-Env.ps1 .env.development
dotnet run --project .\AuthService.API\AuthService.API.csproj --no-launch-profile
```

Development Swagger is served at the base URL configured in `ASPNETCORE_URLS`
plus `/swagger`.

### Staging and production

The following is deployment guidance, not a preconfigured deployment:

- Host the published ASP.NET Core application on a supported .NET hosting
  platform behind a TLS-terminating ingress/reverse proxy.
- Use a managed SQL Server instance with backups, encryption, and restricted
  network access.
- Set `ASPNETCORE_ENVIRONMENT=Production`, restrict `AllowedHosts`, and supply
  secrets via the platform's secret manager.
- Keep Swagger unavailable publicly unless protected and intentionally enabled.
- Run database migration scripts as a controlled release step.
- Configure trusted proxy addresses and verify forwarded scheme/IP behavior.
- Add health probes, centralized logs, alerts, and rollback procedures before
  sending production traffic.

For a cloud deployment such as Azure App Service plus Azure SQL, configure the
hosting plan, database, networking, identity, TLS, logging, secrets, migration
stage, and scaling independently. This repository does not include Azure
resources or a validated cloud deployment guide.

### Docker Compose

The Compose stack runs the API, SQL Server, and RabbitMQ for local development.
Copy `.env.compose.example` to `.env.compose`, replace its placeholders, and
generate a local RSA key pair:

```powershell
Copy-Item .env.compose.example .env.compose
.\scripts\generate-jwt-keypair.ps1
```

Set `JWT_PRIVATE_KEY_PATH` to the generated private-key file path and
`JWT_KEY_ID` to the generated key ID in `.env.compose`, then start the stack:

```powershell
docker compose --env-file .env.compose up --build
```

The API is available at `http://localhost:8080`; Swagger is enabled for this
local Development environment. Compose mounts the private key as a file secret,
waits for SQL Server and RabbitMQ health checks, and persists both dependencies
in named volumes. Do not reuse the sample local credentials outside development.
For production, use managed dependencies and platform-managed signing secrets.
There are no Kubernetes manifests.

### Rollback

No automated rollback mechanism exists. Keep the previous application artifact
available, deploy immutable versions, monitor the rollout, and define a
database-compatible rollback or forward-fix for every schema change. Do not
assume an application rollback can reverse a destructive schema migration.

## Monitoring and observability

### Available

- Serilog reads minimum levels from configuration.
- Logs are written to console and to daily rolling files under
  `AuthService.API/logs/auth-service-*.txt`.
- ASP.NET request logging is enabled through `UseSerilogRequestLogging()`.
- Controller actions log registration/login attempts and caught failures.

### Not configured

- No metrics exporter, distributed tracing, alert rules, dashboard, or
  centralized log sink is included. `/health/live` reports process health;
  `/health/ready` checks SQL Server and RabbitMQ.

For production, centralize logs, restrict access and retention, redact personal
data, and alert on sustained 5xx responses, database connectivity/migration
failures, elevated 401/429 rates, and latency.

## Performance and scaling

- EF Core and SQL Server provide the persistence path; there is no application
  cache other than the in-memory rate-limit storage.
- Login and refresh require database/Identity reads; refresh additionally
  persists token rotation.
- JWT validation is local to each API instance; refresh-token checks require the
  shared database.
- The in-memory rate limiter does not provide consistent limits across
  instances. Replace it with a distributed store or gateway-level limits when
  scaling out.
- The application defines no custom query indexes for contact/address lookups.
  Refresh-token hashes have a unique lookup index.
- No benchmark or load-test results are included. Do not infer capacity from a
  successful local build or smoke check.

## Maintenance

Regular maintainers should:

- Keep .NET and NuGet dependencies on supported, patched versions and review
  compatibility before upgrades.
- Run restore, build, tests, and dependency/security scans for dependency
  changes.
- Review database migrations and confirm they are included in source control.
- Rotate credentials and signing secrets under a documented procedure.
- Inspect log volume, retention, access, and personal-data exposure.
- Test database backups and restore procedures periodically.
- Review rate-limit effectiveness, authentication abuse signals, and role
  assignment behavior.
- Update this README and API examples whenever endpoints or configuration
  change.

For a .NET major-version upgrade, update target frameworks, packages, hosting
runtime, CI (once present), and deployment images together; run migration and
authentication regression tests before release.

## Contributing

No `CONTRIBUTING.md`, code-style configuration, or branch policy is present.
Until maintainers define one, contributors should:

1. Open an issue or discussion for a substantial behavior or schema change.
2. Create a focused branch from the default branch.
3. Keep changes scoped and preserve the Core → Infrastructure → API dependency
   direction.
4. Add or update tests when test infrastructure is introduced.
5. Run `dotnet build .\AuthService.slnx` and document any unverified behavior.
6. Include reviewed migration files for schema changes and keep secrets out of
   commits.
7. Open a pull request with context, validation results, security impact, and
   migration/deployment notes.

Use descriptive commits and avoid unrelated formatting or generated build
artifacts. A formal license and contribution policy require maintainer approval.

## FAQ and troubleshooting

### The API starts, but registration/login returns errors or the logs show `Invalid object name 'Roles'`.

The schema may not exist in the configured database. Verify the SQL Server
connection and apply the checked-in migration with `dotnet ef database update`.
Startup applies migrations and stops on failure, so the process will not serve
requests against an uninitialized database.

### `dotnet ef` cannot find a migration or DbContext.

Ensure `dotnet-ef` 8.x is installed, use `AuthService.Infrastructure` as the
project containing the context, and specify `AuthService.API` as the startup
project. See the migration commands above.

### The API fails during startup because the JWT key is missing.

Set `Jwt__PrivateKeyPath` to a readable RSA private-key PEM file of at least
2048 bits and set `Jwt__KeyId`. The application validates both at startup.
Generate a local key with `scripts\generate-jwt-keypair.ps1`; never commit the
private key.

### Swagger is unavailable.

Swagger is registered only when the environment is Development. Set
`ASPNETCORE_ENVIRONMENT=Development` locally and use the configured launch
profile/port.

### A request returns 401.

For protected routes, send a valid unexpired JWT as
`Authorization: Bearer <token>`. Confirm client and API use the same signing
secret, issuer, and audience. A blocked account cannot log in or refresh.

### A request returns 429.

Check `RateLimiting__GlobalPermitLimit`, `RateLimiting__LoginPermitLimit`, and
`RateLimiting__WindowSeconds`, then wait for the configured window. Counters
are in memory and shared only within one process.

### LocalDB is unavailable on this operating system.

LocalDB is Windows-oriented. Configure `ConnectionStrings__DefaultConnection`
to a reachable SQL Server instance suitable for your environment.

## Roadmap and current limitations

The following items are not implemented or configured today; they are candidates
for future work, not delivery commitments:

- Add metrics, distributed tracing, centralized log export, and operational
  alerts.
- Add a production email delivery provider and email integration monitoring.
- Add Kubernetes/cloud deployment assets if those deployment targets are
  adopted.
- Define release/versioning policy, support channels, contribution policy, and
  project license.

## License

No `LICENSE` file or license declaration was found. Until the repository owner
adds one, no open-source usage, modification, or redistribution license should
be assumed. Contact the owner for permission before reusing or distributing
this project.

## Support and vulnerability reports

No support address, community forum, or dedicated security contact is defined
in the repository. For project questions or reproducible bugs, use the
repository's issue tracker if available and include reproduction steps, runtime
version, and sanitized logs. Never include passwords, bearer tokens, refresh
tokens, connection strings, or signing keys.

For security-sensitive reports, do not file public exploit details. Use GitHub
private vulnerability reporting if enabled; otherwise contact the maintainers
privately and coordinate disclosure.

## Appendix: useful commands and glossary

### Useful commands

```powershell
# Show SDK information
dotnet --info

# Restore and build
dotnet restore .\AuthService.slnx
dotnet build .\AuthService.slnx --no-restore

# Run setup, API, or API with hot reload
.\scripts\setup.ps1
.\scripts\run.ps1
.\scripts\run-dev.ps1

# Run unit/integration tests
.\scripts\test.ps1
.\scripts\test-integration.ps1

# Check the local Swagger endpoint (development template)
Invoke-WebRequest http://localhost:5170/swagger/index.html
```

### Glossary

| Term | Meaning |
| --- | --- |
| Access token | Short-lived signed JWT sent to protected endpoints. |
| EF Core | Entity Framework Core, the ORM used to map entities to SQL Server. |
| Identity | ASP.NET Core's user, password, role, and claim management framework. |
| Migration | Versioned EF Core schema change used to create/update the database. |
| Refresh token | Random, longer-lived token stored server-side and rotated to obtain a new access token. |
| Role claim | A role value embedded in a JWT and usable by authorization policies. |
| SQL Server LocalDB | Lightweight SQL Server development instance, commonly used on Windows. |

### References

- [.NET documentation](https://learn.microsoft.com/dotnet/)
- [ASP.NET Core documentation](https://learn.microsoft.com/aspnet/core/)
- [ASP.NET Core Identity](https://learn.microsoft.com/aspnet/core/security/authentication/identity)
- [EF Core migrations](https://learn.microsoft.com/ef/core/managing-schemas/migrations/)
- [ASP.NET Core JWT bearer authentication](https://learn.microsoft.com/aspnet/core/security/authentication/)
- [OWASP Cheat Sheet Series](https://cheatsheetseries.owasp.org/)
