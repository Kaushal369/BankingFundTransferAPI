# Banking Fund Transfer API

A production-oriented, single-currency (`INR`), internal **Banking Fund Transfer API** built with **.NET 8 (C# 12)** and **MySQL 8.4 (InnoDB)** following a clean 4-project architecture.

Implements customer onboarding, JWT authentication with rotating refresh tokens and reuse detection, granular account freeze rules, atomic double-entry fund transfers with pessimistic ordered locking, `ProcessingToken`-fenced idempotency (`TX1`/`TX2`/`TX3`), `Asia/Kolkata` (IST) daily transfer limits, paginated transaction history, structured Serilog observability, rate limiting, security headers, health checks, and append-only audit logging.

---

## Technology Stack

- **.NET 8 (LTS)** / **ASP.NET Core 8 Web API** / **C# 12**
- **MySQL 8.4 (InnoDB)** (`utf8mb4` / `utf8mb4_0900_ai_ci`, UTC server timezone, `READ-COMMITTED`)
- **Entity Framework Core 8.0.13** + **Pomelo.EntityFrameworkCore.MySql 8.0.3**
- **AutoMapper 13.0.1** *(see known advisories note below)*
- **FluentValidation 11.11.0**
- **Serilog.AspNetCore 8.0.3** (+ Environment & Thread enrichers)
- **JWT Bearer Authentication** (`HS256`) + ASP.NET Core `PasswordHasher<Customer>` (PBKDF2-HMAC-SHA512)
- **Swashbuckle.AspNetCore 6.6.2** (Swagger / OpenAPI, Development only)
- **xUnit 2.9.2**, **FluentAssertions 6.12.2**, **NSubstitute 5.3.0**, **Microsoft.AspNetCore.Mvc.Testing 8.0.13**
- **Docker Compose** (local MySQL 8.4 only; .NET API runs on the Windows host during local dev)

---

## Architecture & Project Structure

Clean Architecture with strict inward dependency direction (Domain has zero dependencies):

```text
BankingFundTransferAPI/
├── docker/
│   ├── docker-compose.yml                  # Local MySQL 8.4 (named volume, UTC, READ-COMMITTED, health check)
│   └── .env.example                        # Template for gitignored docker/.env
├── src/
│   ├── BankingFundTransfer.Domain/         # Entities (8), enums, AccountNumberMasker, LedgerInvariantChecker, DomainException
│   ├── BankingFundTransfer.Application/    # DTOs, FluentValidation, AutoMapper profiles, services, interfaces, options
│   ├── BankingFundTransfer.Infrastructure/ # BankingDbContext, Fluent configs, migrations, TransferExecutor, repos, security, IST clock, dev seeder
│   └── BankingFundTransfer.API/            # v1 Controllers, middleware (CorrelationId, SecurityHeaders, GlobalException), Serilog, Swagger, RateLimiting, HealthChecks
├── tests/
│   ├── BankingFundTransfer.UnitTests/      # Unit tests (42 tests)
│   └── BankingFundTransfer.IntegrationTests/ # HTTP, middleware, observability & real MySQL 8.4 concurrency/read tests (31 tests)
├── .gitignore
├── BankingFundTransferAPI.sln
├── dotnet-tools.json                       # Pinned local dotnet-ef 8.0.13
└── README.md
```

### Database Schema (8 Tables)
`Customers` (`Role`: `CUSTOMER` / `ADMIN`) · `Accounts` · `DailyTransferLimits` (`TransferDateLocal` in `Asia/Kolkata` IST) · `Transactions` (`TRANSFER`, `OPENING_BALANCE`, `DEPOSIT` with `DepositChannel`, `ExternalReference`, `InitiatedByCustomerId`) · `TransactionEntries` · `IdempotencyRequests` (`OperationType` + `ProcessingToken` fencing + cached `201`/`404`/`409`/`422`) · `RefreshTokens` (hashed + `TokenFamilyId`) · `AuditLogs` (minimal append-only security/admin audit).

> **Ledger Scope Note:** Admin-initiated `DEPOSIT` transactions (`POST /api/v1/deposits`) record a single `COMPLETED` transaction (`SourceAccountId = NULL`) and a single `CREDIT` ledger entry alongside the atomic balance increment. A separate bank treasury/clearing GL counterpart account is intentionally outside the current project scope. Customer-to-customer `TRANSFER` transactions continue to enforce strict two-sided double-entry invariants.

---

## Prerequisites

- **.NET 8 Runtime** (`net8.0`) + .NET 8 SDK (or newer SDK able to compile `net8.0`, e.g., .NET 11)
- **Docker Desktop** (for local MySQL 8.4 only)
- **Git**

---

## Local Setup

### 1. Configure Local MySQL 8.4 Environment

```powershell
Copy-Item docker\.env.example docker\.env
```

Edit `docker\.env` and replace placeholder passwords with strong local passwords. If host port `3306` is already occupied, set `MYSQL_HOST_PORT=3307` in `docker\.env`. **Never commit `docker/.env`.**

### 2. Start MySQL 8.4 (Docker Desktop)

```powershell
docker compose -f docker\docker-compose.yml --env-file docker\.env up -d
docker compose -f docker\docker-compose.yml --env-file docker\.env ps
```

Wait until `banking-mysql-84` reports status `healthy`.

### 3. Configure Secrets (`dotnet user-secrets`)

Do **not** commit passwords or signing keys in `appsettings.json`. Run inside `src\BankingFundTransfer.API`:

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=127.0.0.1;Port=<MYSQL_HOST_PORT>;Database=banking_fund_transfer;User Id=banking_app;Password=<YOUR_LOCAL_DB_PASSWORD>;SslMode=None;AllowPublicKeyRetrieval=True;Connection Timeout=15;"
dotnet user-secrets set "Jwt:SigningKey" "<RANDOM_SECRET_AT_LEAST_32_BYTES>"
```

> **TLS Note:** `AllowPublicKeyRetrieval=True` is only for local non-TLS Docker MySQL 8.4 (`caching_sha2_password`). In staging/production, enforce `SslMode=Required` (or `VerifyFull`) and remove `AllowPublicKeyRetrieval=True`.

### 4. Configuration Defaults (Non-Secret)

| Key | Default | Notes |
| --- | --- | --- |
| `CurrencyOptions:DefaultCurrency` | `INR` | ISO 4217 uppercase, validated at startup |
| `TransferLimits:MinTransferAmount` | `1.00` | `₹1.00` |
| `TransferLimits:MaxSingleTransferAmount` | `100000.00` | `₹100,000.00` |
| `TransferLimits:DefaultDailyTransferLimitAmount` | `200000.00` | `₹200,000.00` |
| `TransferLimits:BusinessTimeZoneId` | `Asia/Kolkata` | Daily limits reset at IST midnight (`18:30:00 UTC`) |
| `DepositLimits:MinDepositAmount` | `1.00` | `₹1.00` |
| `DepositLimits:MaxSingleDepositAmount` | `1000000.00` | `₹1,000,000.00` |
| `Jwt:AccessTokenExpiryMinutes` | `15` | Short-lived HS256 JWT |
| `Jwt:RefreshTokenExpiryDays` | `7` | Rotating opaque token (SHA-256 hash stored) |
| `RateLimiting:AuthPermitLimit` | `10` | Fixed window per IP per `60s` |
| `RateLimiting:TransferPermitLimit` | `15` | Sliding window per user/IP per `60s` |
| `RateLimiting:DepositPermitLimit` | `20` | Sliding window per user/IP per `60s` |
| `RateLimiting:GlobalPermitLimit` | `120` | Fixed window per user/IP per `60s` |

---

## EF Core Migrations & Seeding

Restore the pinned local `dotnet-ef 8.0.13` tool first:

```powershell
dotnet tool restore
```

Generate a new migration (offline via `BankingDbContextFactory`):

```powershell
dotnet ef migrations add <MigrationName> `
  --project src\BankingFundTransfer.Infrastructure `
  --startup-project src\BankingFundTransfer.Infrastructure `
  --output-dir Persistence\Migrations
```

Apply migrations to your local Docker MySQL 8.4 database:

```powershell
dotnet ef database update `
  --project src\BankingFundTransfer.Infrastructure `
  --startup-project src\BankingFundTransfer.Infrastructure `
  --connection "Server=127.0.0.1;Port=<MYSQL_HOST_PORT>;Database=banking_fund_transfer;User Id=banking_app;Password=<YOUR_LOCAL_DB_PASSWORD>;SslMode=None;AllowPublicKeyRetrieval=True;"
```

### Development Seed Data

`DatabaseSeeder` (`Infrastructure/Persistence/Seed/DatabaseSeeder.cs`) is:
- **Strictly Development-only** (no-op when `isDevelopment == false`).
- **Idempotent** (safe to run repeatedly without duplicate rows).
- Uses the approved **single-sided `OPENING_BALANCE` exception** (`SourceAccountId = NULL`, 1 `CREDIT` entry — **not** double-entry). Double-entry (`1 DEBIT + 1 CREDIT`) applies strictly to customer `TRANSFER` rows.
- Global reconciliation rule: `SUM(ALL CREDITS) - SUM(ALL DEBITS) == SUM(OPENING_BALANCE)`.
- Seeded demo accounts use a non-loginable password placeholder until explicitly provisioned for local login.

---

## Authentication Flow

1. **Register** (`POST /api/v1/auth/register`) creates a `Customer` (PBKDF2-HMAC-SHA512 password hash) and atomically auto-creates one default `SAVINGS` account (`0.00 INR`, `ACTIVE`), recording `CUSTOMER_REGISTERED` and `ACCOUNT_CREATED` in `AuditLogs`.
2. **Login** (`POST /api/v1/auth/login`) returns a 15-minute JWT (`sub`, `jti`, `iat`, `nbf`, `exp`, `iss`, `aud`) and a 64-byte CSPRNG opaque refresh token (stored only as SHA-256 hash in `RefreshTokens`).
3. **Refresh** (`POST /api/v1/auth/refresh-token`) rotates the token within the same `TokenFamilyId`. Presenting a previously revoked token triggers **reuse detection**, revoking the entire token family and logging `REFRESH_TOKEN_REUSE_DETECTED` in `AuditLogs`.
4. **Logout** (`POST /api/v1/auth/logout`, Bearer JWT required) revokes the caller's refresh token and logs `LOGOUT`.

---

## API Endpoints

| Area | Method & Path | Auth | Notes |
| --- | --- | --- | --- |
| **Auth** | `POST /api/v1/auth/register` | Public (`AuthPolicy`) | Creates customer + default `0.00 INR SAVINGS` account (`201`, `400`, `409`, `429`) |
| **Auth** | `POST /api/v1/auth/login` | Public (`AuthPolicy`) | Returns JWT + refresh token (`200`, `400`, `401`, `403`, `429`) |
| **Auth** | `POST /api/v1/auth/refresh-token` | Public (`AuthPolicy`) | Rotates refresh token; revokes family on reuse (`200`, `400`, `401`, `403`, `429`) |
| **Auth** | `POST /api/v1/auth/logout` | Bearer JWT (`AuthPolicy`) | Revokes refresh token (`204`, `400`, `401`, `403`, `429`) |
| **Customer** | `GET /api/v1/customers/me` | Bearer JWT | Authenticated customer profile (`200`, `401`, `403`, `404`) |
| **Accounts** | `GET /api/v1/accounts?status=` | Bearer JWT | Caller's accounts with masked numbers (`200`, `400`, `401`) |
| **Accounts** | `GET /api/v1/accounts/{accountId}` | Bearer JWT + Owner | Full owned account details + IST daily limit info (`200`, `400`, `401`, `404`) |
| **Accounts** | `GET /api/v1/accounts/{accountId}/balance` | Bearer JWT + Owner | Balance + IST daily remaining & reset time (`200`, `400`, `401`, `404`) |
| **Transfers** | `POST /api/v1/transfers` | Bearer JWT (`TransferPolicy`) | Requires `Idempotency-Key` header; atomic `TX1`/`TX2`/`TX3` (`201`, `400`, `401`, `404`, `409`, `422`, `429`, `503`) |
| **Transactions** | `GET /api/v1/accounts/{accountId}/transactions` | Bearer JWT + Owner | Paginated history (`pageSize` default `20`, max `100`), date/type/status filters (`200`, `400`, `401`, `404`) |
| **Transactions** | `GET /api/v1/transactions/{transactionId}` | Bearer JWT + Party | Sender (`DEBIT`) or receiver (`CREDIT`) view with masked counterparty (`200`, `400`, `401`, `404`) |
| **Health** | `GET /health`, `/health/live`, `/health/ready` | Public (no rate limit) | Sanitized JSON status (`200 Healthy` / `503 Unhealthy`) |

### Swagger UI (Development Only)

Run the API in Development (`ASPNETCORE_ENVIRONMENT=Development`) and open `/swagger` (JSON at `/swagger/v1/swagger.json`). Click **Authorize** and paste your JWT token to call protected endpoints. Swagger is disabled (`404`) outside Development.

### Example Error Responses (RFC 7807 `ProblemDetails`)

```json
{
  "type": "https://httpstatuses.com/429",
  "title": "RATE_LIMIT_EXCEEDED",
  "status": 429,
  "detail": "Too many requests. Please slow down and try again later.",
  "errorCode": "RATE_LIMIT_EXCEEDED",
  "correlationId": "d5d51c20-58b7-4e9a-8a2c-5123456789ab"
}
```

```json
{
  "status": 422,
  "title": "INSUFFICIENT_FUNDS",
  "detail": "Insufficient available balance to complete this transfer.",
  "errorCode": "INSUFFICIENT_FUNDS"
}
```

---

## Testing

### Build & Run Unit + HTTP Integration Tests

```powershell
dotnet restore BankingFundTransferAPI.sln
dotnet build BankingFundTransferAPI.sln --no-restore
dotnet test BankingFundTransferAPI.sln --no-build --filter "FullyQualifiedName!~MySql"
```

### Run Real MySQL 8.4 Concurrency, Locking & Read Tests

Ensure `banking-mysql-84` is running healthy and migrated, then set `BANKING_TEST_MYSQL_CONNECTION` in your shell session only:

```powershell
$env:BANKING_TEST_MYSQL_CONNECTION = "Server=127.0.0.1;Port=<MYSQL_HOST_PORT>;Database=banking_fund_transfer;User Id=banking_app;Password=<YOUR_LOCAL_DB_PASSWORD>;SslMode=None;AllowPublicKeyRetrieval=True;Connection Timeout=15;"
dotnet test BankingFundTransferAPI.sln --no-build
```

---

## Production Deployment Considerations

Before deploying beyond local development:
- **TLS everywhere:** Enforce HTTPS termination for the API (`UseHsts`, redirect HTTP→HTTPS) and MySQL `SslMode=Required` / `VerifyFull` (remove `AllowPublicKeyRetrieval=True`).
- **Secrets management:** Inject `ConnectionStrings:DefaultConnection` and `Jwt:SigningKey` from a vault/secret manager (never `appsettings.json`).
- **Distributed rate limiting:** Built-in in-memory rate limiting is per-instance; use an API gateway/reverse proxy (e.g., Nginx, Envoy, Azure Front Door) when scaling horizontally.
- **Database operations:** Automated backups, point-in-time recovery, least-privilege MySQL user (separate migration role vs. runtime DML role), monitoring/alerting on `1213`/`1205` lock retries and `/health/ready`, and periodic cleanup of expired `IdempotencyRequests` and `RefreshTokens`.
- **Observability:** Ship structured Serilog JSON logs to a centralized log aggregator (OpenTelemetry/Seq/ELK/Datadog) and configure dashboards & alerts on `5xx`, `503`, `429`, and `REFRESH_TOKEN_REUSE_DETECTED` events.
- **CI/CD & Supply Chain:** Add a GitHub Actions pipeline with MySQL 8.4 service container, secret scanning, and address the 3 known `NU1903` advisories on `AutoMapper 13.0.1`.
- **Pomelo / MySQL 8.4:** Validate future EF Core / Pomelo upgrades (Pomelo `8.0.x` aligns with EF Core 8; official MySQL 8.4 CI matrix was expanded in Pomelo `9.0` / EF Core 9).
