# Environment and Configuration Strategy

This document is the source of truth for runtime configuration in Auth Service.
The committed `.env*.example` files are templates, not secret-bearing
deployments. The ASP.NET Core application reads the standard .NET configuration
keys shown below; it does **not** load dotenv files automatically.

## Configuration architecture

```mermaid
flowchart TD
    Defaults["No secret-bearing appsettings defaults"]
    EnvFile["Ignored local .env file"]
    Loader["scripts/Common.ps1<br/>setup / run / migration scripts"]
    UserSecrets[".NET User Secrets<br/>Development only"]
    SecretStore["Platform secret manager"]
    Env["Process environment variables"]
    Config["ASP.NET Core IConfiguration"]
    Validate["AuthServiceSettings startup validation"]
    Services["API, Identity, EF Core and JWT services"]

    EnvFile --> Loader
    Loader --> Env
    UserSecrets --> Config
    Env --> Config
    Defaults --> Config
    Config --> Validate
    Validate --> Services
    SecretStore --> Env
```

Configuration precedence follows the ASP.NET Core WebApplication defaults:
environment variables override appsettings and User Secrets. The checked-in
appsettings files intentionally contain no application settings. Local secrets
can be supplied through the ignored `.env.development` file or .NET User
Secrets; staging and production secrets must come from the hosting platform's
secret manager. The PowerShell scripts import dotenv values into their current
process and pass them to child processes; the API itself does not parse dotenv
files.

Use the native ASP.NET Core keys (`ASPNETCORE_ENVIRONMENT`,
`ASPNETCORE_URLS`, and double-underscore nested configuration keys) rather
than introducing parallel `APP_*`, `DB_*`, or `JWT_*` aliases. This avoids a
custom mapping layer and duplicate sources of truth.

## Runtime environment variable reference

The following are the configuration variables currently consumed by the
application. “Required” means required for application startup unless noted.
Security levels: **Critical** means secret/credential; **High** means security
policy or externally reachable behavior; **Moderate** means operational
configuration; **Low** means non-sensitive metadata.

| Variable | Purpose | Type | Example | Required | Security | Default recommendation |
| --- | --- | --- | --- | --- | --- | --- |
| `ASPNETCORE_ENVIRONMENT` | Select ASP.NET Core environment and Swagger visibility. | String enum | `Development`, `Testing`, `Staging`, `Production` | No (framework defaults to `Production`) | Moderate | Set explicitly; `Development` only on a developer machine. |
| `ASPNETCORE_URLS` | Kestrel bind addresses and ports. | Semicolon-separated URLs | `http://localhost:5170` | No | High | Bind a local loopback address in development; bind the container interface behind a trusted TLS-terminating proxy in production. |
| `AllowedHosts` | ASP.NET Core host filtering allowlist. | Semicolon-separated host names | `localhost;127.0.0.1` | Yes | High | Explicit service hostnames; wildcard `*` is rejected in Production. |
| `ConnectionStrings__DefaultConnection` | SQL Server connection string used by EF Core and Identity. | SQL Server connection string | LocalDB string in `.env.development.example` | Yes | Critical | LocalDB for Windows development; managed SQL Server with encryption and least-privilege identity elsewhere. |
| `Jwt__PrivateKeyPath` | Path to the RSA private-key PEM used to sign access JWTs. | Readable PEM file with an RSA key of at least 2048 bits | `secrets/auth-service-private.pem` | Yes | Critical | Mount the key from a secret manager; never commit or log the private key. |
| `Jwt__KeyId` | JWT header key ID and JWKS key identifier. | 1-128 ASCII letters, digits, `.`, `_`, or `-` | `authservice-prod-2026-01` | Yes | High | Assign a unique ID to each signing key; publish the corresponding public key at `/.well-known/jwks.json`. |
| `Jwt__Issuer` | JWT issuer claim and bearer validation issuer. | Non-empty string | `AuthService` | Yes | High | Stable, environment-specific identifier; match issuance and validation. |
| `Jwt__Audience` | JWT audience claim and bearer validation audience. | Non-empty string | `AuthService-Clients` | Yes | High | Restrict to intended clients and keep consistent across API and token consumers. |
| `Email__PublicBaseUrl` | Public origin used for confirmation and reset links; request Host headers are ignored. | Absolute HTTP(S) origin | `https://auth.example.com` | Yes | High | Use the externally reachable API origin; Production requires HTTPS. |
| `Jwt__AccessTokenExpirationMinutes` | Access JWT lifetime and login response expiry. | Positive integer | `15` | Yes | High | Short lifetime appropriate to clients and risk; current samples use 15 minutes. |
| `Jwt__RefreshTokenExpirationDays` | Lifetime of persisted refresh-token records. | Positive integer | `7` | Yes | High | Use a limited lifetime aligned with session policy; current samples use 7 days. |
| `Identity__Password__RequireDigit` | Identity password digit requirement. | Boolean | `true` | Yes | High | `true`. |
| `Identity__Password__RequiredLength` | Identity minimum password length, used by both registration and password changes. | Integer from 8 to 100 | `8` | Yes | High | Set the single password policy here; both password flows use ASP.NET Core Identity validation. |
| `Identity__Password__RequireNonAlphanumeric` | Identity special-character requirement. | Boolean | `false` | Yes | High | `false` is consistent with the current policy; no separate DTO password complexity rule is applied. |
| `Identity__Password__RequireUppercase` | Identity uppercase-letter requirement. | Boolean | `true` | Yes | High | `true` to preserve current behavior. |
| `Identity__Password__RequireLowercase` | Identity lowercase-letter requirement. | Boolean | `true` | Yes | High | `true` to preserve current behavior. |
| `Identity__User__RequireUniqueEmail` | Require unique email addresses in Identity. | Boolean | `true` | Yes | High | `true`. |
| `BootstrapAdmin__Email` | Email for the first seeded administrator. Configure with username and password; optional. | Email address | Not set | No | High | Configure all three bootstrap values only through a secret manager. |
| `BootstrapAdmin__Username` | Username for the first seeded administrator. Configure with email and password; optional. | Non-empty string | Not set | No | Moderate | Choose a unique administrative username. |
| `BootstrapAdmin__Password` | Initial first-administrator password. Configure with email and username; optional. | Secret string | Injected secret | No | Critical | Set through a secret manager; Identity validates it and the application never logs it. |
| `Features__RegistrationEnabled` | Enable or hide the public registration route. | Boolean | `true` | No | High | Explicitly set per environment; consider `false` where account creation is controlled elsewhere. Missing value defaults to `true`. |
| `RateLimiting__GlobalPermitLimit` | Maximum requests per client IP in the fixed window. | Positive integer | `60` | No | High | Tune to traffic and abuse risk; counters are in-memory per process. |
| `RateLimiting__LoginPermitLimit` | Maximum login requests per client IP in the fixed window. | Positive integer | `5` | No | High | Keep stricter than the global limit; account lockout is also enabled. |
| `RateLimiting__WindowSeconds` | Fixed-window length for both rate-limit policies. | Positive integer seconds | `60` | No | Moderate | Keep a short, explicit window. |
| `ForwardedHeaders__KnownProxies__0` | IP address of a trusted reverse proxy allowed to supply forwarded headers. Add numeric entries for additional proxies. | IP address | None | No | High | Leave unset unless deployed behind a known proxy; never trust caller-supplied forwarding headers. |
| `RabbitMQ__Host` | RabbitMQ broker hostname. | Hostname | `localhost` | Yes outside Testing | High | Use the broker's internal DNS name in containers and a private network endpoint in deployed environments. |
| `RabbitMQ__Port` | RabbitMQ AMQP(S) port. | Integer from 1 to 65535 | `5672` locally, `5671` with TLS | No (defaults to `5672`) | Moderate | Use `5671` with TLS enabled for remote production brokers. |
| `RabbitMQ__UseSsl` | Enable TLS with normal certificate validation for the RabbitMQ connection. | Boolean | `false` locally, `true` in staging/production | No (defaults to `false`) | High | Enable for remote brokers and ensure the host name matches the broker certificate. |
| `RabbitMQ__Username` | RabbitMQ application username. | Non-empty string | `authservice` | Yes outside Testing | High | Use a dedicated least-privilege account. |
| `RabbitMQ__Password` | RabbitMQ application password. | Secret string | Injected secret | Yes outside Testing | Critical | Supply from a secret manager; never reuse development credentials. |
| `RabbitMQ__VirtualHost` | RabbitMQ virtual host. | String | `/` | No (defaults to `/`) | Moderate | Give this service a dedicated virtual host where practical. |
| `RabbitMQ__Exchange` | Durable topic exchange for outbox events. | Non-empty string | `auth.events` | Yes outside Testing | Low | Keep the exchange name consistent with consumers. |
| `RabbitMQ__Queue` | Durable queue bound for registration events. | Non-empty string | `authservice.user-registered` | Yes outside Testing | Low | Provision consumers with the matching queue and binding. |
| `RabbitMQ__RoutingKey` | Routing key used for user registration events. | Non-empty string | `user.registered` | Yes outside Testing | Low | Treat this value as part of the event contract. |
| `RabbitMQ__PollIntervalSeconds` | Delay between empty/error outbox batches. | Positive integer | `2` | No (defaults to `2`) | Moderate | Tune to expected event rate and broker recovery behavior. |
| `RabbitMQ__BatchSize` | Maximum outbox rows claimed per batch. | Positive integer | `10` | No (defaults to `10`) | Moderate | Keep batches bounded to limit lock duration and memory use. |
| `RabbitMQ__LockDurationSeconds` | Outbox claim lease duration. | Positive integer | `60` | No (defaults to `60`) | Moderate | Keep longer than expected publish time; expired claims are retried. |
| `Serilog__MinimumLevel__Default` | Minimum application log event level. | Serilog level enum | `Information` | No | Moderate | `Information` in production; `Debug` only in local development. |
| `Serilog__MinimumLevel__Override__Microsoft` | Framework log level override. | Serilog level enum | `Warning` | No | Low | `Warning`. |
| `Serilog__MinimumLevel__Override__System` | System log level override. | Serilog level enum | `Warning` | No | Low | `Warning`. |
| `Logging__FilePath` | Optional rolling file sink path; if empty/omitted, console only. | File path | `logs/auth-service-.log` | No | Moderate | Omit in container/cloud environments and use standard output; use a managed persistent/logging sink where needed. |
| `Logging__FileRollingInterval` | Rolling interval when a file sink is enabled. | Serilog `RollingInterval` enum | `Day` | No | Low | `Day`; ignored when file logging is disabled. |

### .NET configuration shape

Double underscores map to nested `IConfiguration` keys. For example:

```text
Jwt__AccessTokenExpirationMinutes=15
```

is read as:

```csharp
configuration["Jwt:AccessTokenExpirationMinutes"]
```

Rate-limit values use the built-in ASP.NET Core fixed-window rate limiter.
Forwarded-header proxy addresses use numeric indexes, for example
`ForwardedHeaders__KnownProxies__0`.

### Generic template variables and implementation status

Do not set values for the following generic names unless the application is
extended to consume them. They are intentionally **not** emitted as active
settings in the dotenv templates; an inert environment variable gives a false
sense that a capability is configured.

| Requested template name(s) | Status / canonical approach |
| --- | --- |
| `APP_NAME`, `APP_VERSION` | Assembly/project metadata; no runtime behavior depends on these. Add an explicit service-info option only if a consumer needs it. |
| `APP_ENV` | Use `ASPNETCORE_ENVIRONMENT`. |
| `APP_PORT`, `APP_HOST` | Use `ASPNETCORE_URLS`; it accepts one or more bind URLs. |
| `APP_DEBUG` | No independent debug switch. Use `ASPNETCORE_ENVIRONMENT` and log-level settings; never use a debug flag to expose production details. |
| `API_VERSION`, `API_PREFIX` | Fixed route contract `/api/auth`, not an environment setting. |
| `API_TIMEOUT` | No application-level outbound HTTP client exists to configure. |
| `API_RATE_LIMIT` | Not a single value: use `RateLimiting__GlobalPermitLimit` and `RateLimiting__LoginPermitLimit`. |
| `DB_TYPE`, `DB_HOST`, `DB_PORT`, `DB_NAME`, `DB_USER`, `DB_PASSWORD`, `DB_SSL` | EF Core is currently SQL Server-specific. Use one canonical `ConnectionStrings__DefaultConnection` to avoid ambiguous composition of credentials/options. |
| `JWT_SECRET` | Not used. Configure `Jwt__PrivateKeyPath` and `Jwt__KeyId`; refresh tokens are opaque random values. |
| `JWT_EXPIRES_IN` | Use `Jwt__AccessTokenExpirationMinutes` as an integer number of minutes. |
| `REFRESH_TOKEN_SECRET` | Not applicable; refresh-token values are random and persisted. |
| `REFRESH_TOKEN_EXPIRES` | Use `Jwt__RefreshTokenExpirationDays` as an integer number of days. |
| `ENCRYPTION_KEY`, `SESSION_SECRET` | No application-level encryption key or server-side web session is implemented. Database/password hashing mechanisms have their own keys/configuration. |
| `CORS_ORIGINS` | CORS middleware/policies are not configured. Do not enable cross-origin access by adding an unused variable. |
| `CACHE_PROVIDER`, `REDIS_HOST`, `REDIS_PORT`, `REDIS_PASSWORD`, `CACHE_TTL` | No distributed cache exists. The built-in rate limiter uses process-local in-memory counters. |
| `STORAGE_PROVIDER`, `UPLOAD_PATH`, `MAX_UPLOAD_SIZE` | No upload or object-storage functionality exists. |
| `SMTP_HOST`, `SMTP_PORT`, `SMTP_USER`, `SMTP_PASSWORD`, `SMTP_FROM` | No SMTP implementation is included. `IEmailSender` is the extension point; Development logs generated links with tokens redacted, while other environments fail email delivery unless an implementation is supplied. |
| `LOG_LEVEL`, `LOG_FORMAT`, `LOG_PATH` | Use Serilog keys above. Structured JSON formatting is not explicitly configured; `LOG_FORMAT` is not consumed. |
| `METRICS_ENABLED`, `SENTRY_DSN`, `TRACING_ENABLED` | No metrics, Sentry, or tracing integration exists. Liveness and dependency readiness are available at `/health/live` and `/health/ready`. |
| OpenAI, Azure OpenAI, Anthropic, Gemini variables | No AI/model integration exists. |
| AWS/Azure credentials and subscription variables | No cloud SDK or infrastructure deployment integration exists in the repository. Supply platform-specific credentials only if a future integration needs them. |
| `ENABLE_REGISTRATION` | Use `Features__RegistrationEnabled`. |
| `ENABLE_ANALYTICS`, `ENABLE_CACHE`, `ENABLE_EMAIL_NOTIFICATIONS` | No corresponding feature is implemented. |
| `DOCKER_IMAGE`, `K8S_NAMESPACE` | Build/release/deployment pipeline values, not application process configuration. A Dockerfile and local Compose stack are included; no Kubernetes manifests are present. |

## Duplicate and hard-coded configuration audit

### Corrected by the environment strategy

- No JWT key is stored in appsettings. The RSA private-key PEM and key ID are
  required; startup validates the key format and minimum 2048-bit size.
- JWT issuer, audience, key material, and token lifetimes are loaded once into
  `AuthServiceSettings`, shared by issuance and bearer validation.
- Access-token expiry previously appeared in both JWT generation and the login
  response; both now use `Jwt__AccessTokenExpirationMinutes`.
- The seven-day refresh-token lifetime previously appeared in two controller
  actions; both now use `Jwt__RefreshTokenExpirationDays`.
- Identity password settings use required environment-backed configuration;
  email confirmation is mandatory and cannot be disabled by configuration.
- Confirmation and password-reset links use the validated
  `Email__PublicBaseUrl`, never the incoming Host header.
- Database connection string, rate rules, log levels, and allowed hosts were
  previously embedded in JSON. `appsettings.json` is now empty; examples hold
  the non-secret environment-specific values.
- The rolling log path was a code literal. It is now optional
  `Logging__FilePath`, and the rolling interval can be selected by
  `Logging__FileRollingInterval`.
- The registration feature can be switched off with
  `Features__RegistrationEnabled`.
- Launch-profile ports were fixed in `launchSettings.json`; bind addresses and
  ports now come from `ASPNETCORE_URLS`.

### Deliberate code/policy constants

Not every literal belongs in environment configuration. These describe the API
contract, schema, or security algorithm and should not vary silently between
environments:

- `/api/auth` routes, HTTP verbs, DTO validation messages/shapes, and seeded
  role names (`Admin`, `User`, `Manager`).
- SQL Server provider selection and table/entity mappings. Supporting another
  DB provider requires a code/deployment architecture change, not a `DB_TYPE`
  toggle.
- JWT algorithm (RS256), random refresh-token generation, claims, and
  token algorithms. These are security protocol choices, not tunable values.
- Security response header policy and HSTS policy, which should be reviewed as
  code/security changes rather than weakened with deployment flags.
- Password DTO annotations enforce required values, confirmation matching, and
  a 100-character maximum; Identity applies the configured password policy to
  registration, change, and reset operations. Keep these bounds aligned if the
  policy changes.
- Framework/package versions and target framework in project files; these are
  build inputs, not runtime variables.
- API sample host address in `AuthService.API.http`; it is an editor request
  sample, not the server bind configuration.

## Startup validation

`AuthService.Application.Configuration.AuthServiceSettings.Load` validates
the required SQL connection string, RSA private-key PEM and key ID,
issuer/audience, public email origin, positive token lifetimes, allowed-host
value, and Identity policy values before the host is built. It rejects an
unreadable, invalid, or smaller-than-2048-bit RSA key, non-positive/non-integer
lifetimes, an empty host allowlist, and invalid booleans with an explicit
startup exception. RabbitMQ connection and event settings are also required
outside the Testing environment. Wildcard `*` host filtering is
rejected in Production. Production email links require HTTPS. Bootstrap-admin
credentials must be either all configured or all omitted; an invalid or
incomplete seed configuration stops startup. The optional registration flag
defaults to enabled and rejects values other than `true` or `false`. If file
logging is enabled, the program also validates the rolling interval name.

The validation is intentionally fail-fast: startup should not proceed with
authentication or data access configured with missing/invalid critical values.
The API applies EF Core migrations during startup and stops if migration or role
seeding fails.

## Validation schema example

`.env` is a flat string map, so validate numeric and boolean types after parsing.
This JSON Schema illustrates the required application configuration shape (it
is a documentation example; it is not currently wired as a runtime validator):

```json
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "type": "object",
  "required": [
    "ConnectionStrings__DefaultConnection",
    "AllowedHosts",
    "Jwt__PrivateKeyPath",
    "Jwt__KeyId",
    "Jwt__Issuer",
    "Jwt__Audience",
    "RabbitMQ__Host",
    "RabbitMQ__Username",
    "RabbitMQ__Password",
    "RabbitMQ__Exchange",
    "RabbitMQ__Queue",
    "RabbitMQ__RoutingKey",
    "Email__PublicBaseUrl",
    "Jwt__AccessTokenExpirationMinutes",
    "Jwt__RefreshTokenExpirationDays",
    "Identity__Password__RequiredLength",
    "Identity__Password__RequireDigit",
    "Identity__Password__RequireNonAlphanumeric",
    "Identity__Password__RequireUppercase",
    "Identity__Password__RequireLowercase",
    "Identity__User__RequireUniqueEmail"
  ],
  "properties": {
    "ConnectionStrings__DefaultConnection": { "type": "string", "minLength": 1 },
    "Jwt__PrivateKeyPath": { "type": "string", "minLength": 1 },
    "Jwt__KeyId": { "type": "string", "minLength": 1, "maxLength": 128 },
    "Jwt__Issuer": { "type": "string", "minLength": 1 },
    "Jwt__Audience": { "type": "string", "minLength": 1 },
    "RabbitMQ__Host": { "type": "string", "minLength": 1 },
    "RabbitMQ__Username": { "type": "string", "minLength": 1 },
    "RabbitMQ__Password": { "type": "string", "minLength": 1 },
    "RabbitMQ__Exchange": { "type": "string", "minLength": 1 },
    "RabbitMQ__Queue": { "type": "string", "minLength": 1 },
    "RabbitMQ__RoutingKey": { "type": "string", "minLength": 1 },
    "Email__PublicBaseUrl": { "type": "string", "format": "uri" },
    "Jwt__AccessTokenExpirationMinutes": { "type": "string", "pattern": "^[1-9][0-9]*$" },
    "Jwt__RefreshTokenExpirationDays": { "type": "string", "pattern": "^[1-9][0-9]*$" },
    "Identity__Password__RequiredLength": { "type": "string", "pattern": "^[1-9][0-9]*$" },
    "Identity__Password__RequireDigit": { "type": "string", "enum": ["true", "false"] },
    "Identity__Password__RequireNonAlphanumeric": { "type": "string", "enum": ["true", "false"] },
    "Identity__Password__RequireUppercase": { "type": "string", "enum": ["true", "false"] },
    "Identity__Password__RequireLowercase": { "type": "string", "enum": ["true", "false"] },
    "Identity__User__RequireUniqueEmail": { "type": "string", "enum": ["true", "false"] },
    "Features__RegistrationEnabled": { "type": "string", "enum": ["true", "false"] },
    "AllowedHosts": { "type": "string", "minLength": 1 },
    "ASPNETCORE_URLS": { "type": "string", "minLength": 1 }
  },
  "additionalProperties": true
}
```

The application performs the authoritative startup checks. RabbitMQ settings
may be omitted in the Testing environment.

## Ignore rules and secret handling

The root `.gitignore` excludes local dotenv files while explicitly allowing
the sanitized environment examples:

```gitignore
# Ignore real dotenv files; keep committed templates
.env
.env.*
!.env.example
!.env.development.example
!.env.staging.example
!.env.production.example
!.env.compose.example
```

Never commit:

- JWT signing keys, database passwords/connection strings with credentials,
  SMTP/API keys, cloud credentials, access tokens, refresh tokens, or private
  certificates.
- Filled `.env`, `.env.development`, `.env.staging`, `.env.production`, local
  secrets, database backups, or logs containing personal data.

If a secret is committed, assume it is compromised: revoke/rotate it, inspect
history and access logs, and follow the incident process. Removing it in a later
commit does not remove it from Git history.

## Loading a local dotenv file (PowerShell)

Copy a template to an ignored local file, fill in local-only non-secret values,
then load it into the current shell:

```powershell
Copy-Item .env.development.example .env.development
.\scripts\Import-Env.ps1 .env.development
.\scripts\generate-jwt-keypair.ps1
dotnet run --project .\AuthService.API\AuthService.API.csproj --no-launch-profile
```

The importer accepts simple `KEY=VALUE` lines, ignores comments and blank
values, strips matching surrounding quotes, performs no shell expansion, and
does not print secret values. It is not a full Bash/Docker dotenv parser. For
repeatable local development, keep the private PEM in the ignored `secrets`
directory and use environment variables or User Secrets for its path and key ID.
Script-imported relative key paths are resolved from the repository root before
the API starts. When using User Secrets directly, supply an absolute path:

```powershell
dotnet user-secrets init --project .\AuthService.API\AuthService.API.csproj
$privateKeyPath = (Resolve-Path .\secrets\auth-service-private.pem).Path
dotnet user-secrets set "Jwt:PrivateKeyPath" $privateKeyPath --project .\AuthService.API\AuthService.API.csproj
dotnet user-secrets set "Jwt:KeyId" "<generated-key-id>" --project .\AuthService.API\AuthService.API.csproj
```

The environment provider takes precedence over User Secrets. Do not leave
empty `Jwt__PrivateKeyPath` or `Jwt__KeyId` values in the process environment
when expecting User Secrets to apply.

## Environment separation

| Environment | Configuration template | Secret source | Recommended policy |
| --- | --- | --- | --- |
| Development | `.env.development.example` | Developer process env or .NET User Secrets | LocalDB; Development Swagger; verbose logs only locally; never reuse production keys. |
| Testing | Process environment | Isolated local configuration | RabbitMQ is not configured; the development email sender is used. |
| Staging | `.env.staging.example` | Staging platform secret manager | Separate database, issuer/audience, signing key, and hostname from production; use production-like security with non-production data. |
| Production | `.env.production.example` | Production secret manager/workload identity | HTTPS at trusted ingress, explicit host allowlist, restricted database access, no public Swagger, console/centralized logs, reviewed migrations. |

The staging and production samples contain placeholder database hostnames and
intentionally omit secret values. They are documentation templates, not
deployable configurations. Set production settings through the platform's
configuration and secret-management facility.

## Architecture recommendations

1. Keep ASP.NET Core's native `IConfiguration` hierarchy as the canonical
   configuration API; avoid translating `DB_*`/`JWT_*` aliases.
2. Add strongly typed, options-validated sections for rate limiting and logging
   if configuration grows. Preserve fail-fast validation and include
   environment-specific policy checks (for example, reject wildcard hosts in
   Production).
3. Use the existing `/health/live` and `/health/ready` checks. For production,
   run migrations as an explicit release operation even though the API
   currently applies them at startup.
4. Replace in-memory rate-limit storage with a distributed store or gateway
   limit before horizontal scale-out.
5. Configure trusted proxy addresses explicitly in each deployment and verify
   forwarded IP and HTTPS behavior at the ingress.
6. Use platform identity/workload identity for database and cloud services
   where supported instead of long-lived passwords.
7. Keep `.env` solely as a developer convenience; production should inject
   environment/configuration directly from an orchestrator or secret store.
8. Separate deploy-time settings (image tag, namespace, replica count) from
   application runtime settings; manage them in pipeline/IaC, which this
   repository does not yet contain.

## Security recommendations

- Generate a distinct key per environment with a cryptographic random-number
  generator. Keep it outside source, shell history, build output, and logs.
- Use a secret manager with access controls, audit events, rotation, and
  recovery procedures. Grant applications only the secrets they need.
- Avoid credentials in connection strings when managed identity is available.
  Require encrypted SQL transport and validate certificates.
- Treat public-facing proxy headers and client-ID headers as untrusted unless a
  trusted edge proxy overwrites them.
- Do not place tokens, passwords, or personal data in logging variables or
  diagnostic output.
- Review every configuration change that can weaken identity, HTTPS, host
  filtering, rate limits, or token validation as a security change.
- Avoid one global shared key across Development, Staging, and Production.

## Updating the configuration contract

When adding a setting:

1. Use the existing `Section__Property` naming convention.
2. Decide whether it is actually environment-specific; keep API/security
   invariants in code when appropriate.
3. Add a typed parser/validator and a clear fail-fast error for required values.
4. Add safe values to the neutral and relevant environment example files; never
   add live secrets.
5. Update this reference and the README setup instructions.
6. Validate missing, malformed, and valid values.
7. Check that no duplicate JSON default or conflicting hard-coded runtime value
   remains.
