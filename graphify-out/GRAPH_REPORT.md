# Graph Report - BankingFundTransferAPI  (2026-12-26)

## Corpus Check
- Corpus is ~36,183 words - fits in a single context window. You may not need a graph.

## Summary
- 1379 nodes · 4182 edges · 75 communities (63 shown, 12 thin omitted)
- Extraction: 84% EXTRACTED · 16% INFERRED · 0% AMBIGUOUS · INFERRED: 665 edges (avg confidence: 0.82)
- Token cost: 0 input · 0 output

## Community Hubs (Navigation)
- Deposit & Current User Contracts
- Transfer & Idempotency Execution
- Customer Repository & Service
- Account & Customer Repositories
- Repository Interfaces & Test Fixtures
- Refresh Token Entity & Repository
- API Controllers & HTTP Actions
- README Architecture & Docs
- API Middleware & Validation Imports
- Security & Auth Infrastructure
- Domain Entities & EF Configs
- EF Core MySQL Migrations
- Transfer & Deposit Test Namespaces
- BankingDbContext & Design Factory
- Transaction Entity Model
- Docker Compose MySQL Setup
- Unit of Work Transactions
- TransactionEntry Ledger Entity
- Transaction Read Repository Contract
- Account Entity & Freeze Rules
- Auth DTO Contracts
- Security Service Interfaces
- Auth & Customer Test Imports
- IdempotencyRequest Entity
- Paged Response & Transaction Status
- Transaction Details DTO
- Transaction History Item DTO
- AutoMapper & Query Validation
- Account Status Enum & Listing
- DateTime & IST Business Date
- AuditLog Entity
- Limit Options Validation
- TransactionService & History Query
- Password Hashing Service
- Account Balance DTO
- Domain Helpers & Deposit Validators
- EF Core Fluent Configurations
- Auth FluentValidation Validators
- Auth Integration Test Factory
- JWT Token Service & Options
- Account Details DTO
- Observability & Logout Tests
- API NuGet Packages
- Infrastructure NuGet Packages
- AccountService & List Query
- Result & Error Pattern
- DailyTransferLimit Entity
- Account Summary DTO
- CorrelationId Middleware
- Integration Test Factories
- Global Exception Middleware
- CurrentUser HTTP Context Service
- Rate Limiting Settings
- Refresh Token Rotation & Hashing
- In-Memory Test Store A
- Application NuGet Packages
- IntegrationTests NuGet Packages
- UnitTests NuGet Packages
- In-Memory Test Store B
- In-Memory Test Store C
- MySQL Test Skip Attributes
- Health Check Extensions
- Solution & Domain Project
- Sensitive Data Redactor
- Rate Limiting Policy Extensions
- Swagger OpenAPI Extensions
- AutoMapper Mapping Profiles
- Security Headers Middleware
- AuditActorType Enum
- CustomerStatus Enum
- IdempotencyStatus Enum
- Development Database Seeder
- AccountType Enum
- AuditOutcome Enum
- EntryType Enum

## God Nodes (most connected - your core abstractions)
1. `Customer` - 88 edges
2. `Account` - 73 edges
3. `RefreshToken` - 52 edges
4. `BankingFundTransfer.Domain.Enums` - 52 edges
5. `BankingDbContext` - 46 edges
6. `Transaction` - 45 edges
7. `BankingFundTransfer.Domain.Entities` - 42 edges
8. `BankingFundTransfer.Application.Common.Interfaces` - 41 edges
9. `AuditLog` - 41 edges
10. `Result` - 32 edges

## Surprising Connections (you probably didn't know these)
- `DepositUnitTests` --calls--> `DepositLimitOptions`  [INFERRED]
  tests/BankingFundTransfer.UnitTests/Deposits/DepositUnitTests.cs → src/BankingFundTransfer.Application/Common/Options/DepositLimitOptions.cs
- `TransferUnitTests` --calls--> `TransferLimitOptions`  [INFERRED]
  tests/BankingFundTransfer.UnitTests/Transfers/TransferUnitTests.cs → src/BankingFundTransfer.Application/Common/Options/TransferLimitOptions.cs
- `AuthTestFactory` --references--> `Program`  [EXTRACTED]
  tests/BankingFundTransfer.IntegrationTests/Auth/AuthEndpointsTests.cs → src/BankingFundTransfer.API/Program.cs
- `AuthServiceTests` --references--> `IDateTimeProvider`  [EXTRACTED]
  tests/BankingFundTransfer.UnitTests/Auth/AuthServiceTests.cs → src/BankingFundTransfer.Application/Common/Interfaces/IDateTimeProvider.cs
- `CustomerAccountTests` --references--> `IDateTimeProvider`  [EXTRACTED]
  tests/BankingFundTransfer.UnitTests/Customers/CustomerAccountTests.cs → src/BankingFundTransfer.Application/Common/Interfaces/IDateTimeProvider.cs

## Import Cycles
- None detected.

## Hyperedges (group relationships)
- **Atomic Double-Entry Transfer & Idempotency Flow** — readme_double_entry_transfers, readme_idempotency_tx1_tx2_tx3, readme_ist_daily_limits, readme_table_transactions, readme_table_transaction_entries, readme_table_daily_transfer_limits, readme_table_idempotency_requests [EXTRACTED 1.00]
- **Authentication, Refresh Rotation & Audit Flow** — readme_jwt_auth, readme_refresh_token_rotation, readme_password_hasher, readme_table_customers, readme_table_refresh_tokens, readme_table_audit_logs, readme_audit_logging [EXTRACTED 1.00]
- **4-Project Clean Architecture Layers** — readme_domain_project, readme_application_project, readme_infrastructure_project, readme_api_project [EXTRACTED 1.00]

## Communities (75 total, 12 thin omitted)

### Community 0 - "Deposit & Current User Contracts"
Cohesion: 0.06
Nodes (39): IDepositExecutor, ICurrentUser, CorrelationId, CustomerPublicId, IpAddress, IsAuthenticated, Role, UserAgent (+31 more)

### Community 1 - "Transfer & Idempotency Execution"
Cohesion: 0.08
Nodes (21): IdempotencyClaimOutcome, Claimed, HashMismatch, InProgress, Replay, IdempotencyClaimResult, ITransferExecutor, InitiateTransferRequest (+13 more)

### Community 2 - "Customer Repository & Service"
Cohesion: 0.06
Nodes (23): ICustomerRepository, CustomerService, Customer, Accounts, AuditLogs, CreatedAtUtc, Email, FullName (+15 more)

### Community 3 - "Account & Customer Repositories"
Cohesion: 0.09
Nodes (6): IdempotencyLeaseHelper, FakeAccountRepository, FakeAccountRepository, FakeAccountRepository, FakeAccountRepository, FakeAccountRepository

### Community 4 - "Repository Interfaces & Test Fixtures"
Cohesion: 0.07
Nodes (27): IAccountRepository, IAuditLogRepository, IDailyTransferLimitRepository, IUnitOfWork, AccountRepository, FakeAuditLogRepository, CustomerAccountEndpointsTests, FakeAuditLogRepository (+19 more)

### Community 5 - "Refresh Token Entity & Repository"
Cohesion: 0.08
Nodes (19): IRefreshTokenRepository, RefreshToken, CreatedAtUtc, CreatedByIp, Customer, CustomerId, ExpiresAtUtc, Id (+11 more)

### Community 6 - "API Controllers & HTTP Actions"
Cohesion: 0.11
Nodes (9): AccountsController, AuthController, CustomersController, DepositsController, TransactionsController, TransfersController, AppError, ICustomerService (+1 more)

### Community 7 - "README Architecture & Docs"
Cohesion: 0.07
Nodes (41): v1 REST API Endpoints, BankingFundTransfer.API, BankingFundTransfer.Application, Append-Only Audit Logging, AutoMapper 13.0.1, Banking Fund Transfer API, 4-Project Clean Architecture, Database Schema (8 Tables) (+33 more)

### Community 8 - "API Middleware & Validation Imports"
Cohesion: 0.16
Nodes (5): BankingFundTransfer.API.Middleware, BankingFundTransfer.API.Controllers.v1, BankingFundTransfer.Application.Services, BankingFundTransfer.API.Extensions, BankingFundTransfer.Application.Common.Models

### Community 9 - "Security & Auth Infrastructure"
Cohesion: 0.11
Nodes (6): BankingFundTransfer.Infrastructure, BankingFundTransfer.API.Services, BankingFundTransfer.Application, BankingFundTransfer.Infrastructure.Security, BankingFundTransfer.Application.Common.Options, BankingFundTransfer.UnitTests.Auth

### Community 10 - "Domain Entities & EF Configs"
Cohesion: 0.18
Nodes (4): BankingFundTransfer.Domain.Entities, BankingFundTransfer.Infrastructure.Persistence.Seed, BankingFundTransfer.Infrastructure.Persistence.Configurations, BankingFundTransfer.Domain.Enums

### Community 11 - "EF Core MySQL Migrations"
Cohesion: 0.14
Nodes (4): BankingFundTransfer.Infrastructure.Persistence.Migrations, InitialCreate, AddAdminRoleAndDepositSupport, BankingDbContextModelSnapshot

### Community 12 - "Transfer & Deposit Test Namespaces"
Cohesion: 0.17
Nodes (10): BankingFundTransfer.UnitTests.Transfers, BankingFundTransfer.Application.Common.Interfaces, BankingFundTransfer.IntegrationTests.Transactions, BankingFundTransfer.Application.Validators.Transfers, BankingFundTransfer.Infrastructure.Persistence, BankingFundTransfer.Infrastructure.Time, BankingFundTransfer.Application.DTOs.Transfers, BankingFundTransfer.IntegrationTests.Deposits (+2 more)

### Community 13 - "BankingDbContext & Design Factory"
Cohesion: 0.10
Nodes (12): BankingDbContext, Accounts, Customers, IdempotencyRequests, RefreshTokens, TransactionEntries, Transactions, UtcDateTimeConverter (+4 more)

### Community 14 - "Transaction Entity Model"
Cohesion: 0.08
Nodes (23): Transaction, Amount, CompletedAtUtc, Currency, DepositChannel, Description, DestinationAccount, DestinationAccountId (+15 more)

### Community 15 - "Docker Compose MySQL Setup"
Cohesion: 0.09
Nodes (22): name, MYSQL_DATABASE, MYSQL_PASSWORD, MYSQL_ROOT_PASSWORD, MYSQL_USER, interval, retries, start_period (+14 more)

### Community 16 - "Unit of Work Transactions"
Cohesion: 0.14
Nodes (5): UnitOfWork, FakeUnitOfWork, FakeUnitOfWork, FakeUnitOfWork, FakeUnitOfWork

### Community 17 - "TransactionEntry Ledger Entity"
Cohesion: 0.13
Nodes (15): TransactionEntry, Account, AccountId, Amount, BalanceAfter, BalanceBefore, CreatedAtUtc, Currency (+7 more)

### Community 18 - "Transaction Read Repository Contract"
Cohesion: 0.22
Nodes (6): ITransactionReadRepository, TransactionHistoryFilter, TransactionReadProjection, TransactionReadRepository, FakeTransactionReadRepository, FakeTransactionReadRepository

### Community 19 - "Account Entity & Freeze Rules"
Cohesion: 0.10
Nodes (18): Account, AccountNumber, AccountType, AvailableBalance, CreatedAtUtc, Currency, Customer, CustomerId (+10 more)

### Community 20 - "Auth DTO Contracts"
Cohesion: 0.28
Nodes (5): AuthTokenResponse, DefaultAccountSummaryDto, LoginRequest, RegisterRequest, RegisterResponse

### Community 21 - "Security Service Interfaces"
Cohesion: 0.22
Nodes (7): IJwtTokenService, IPasswordHasherService, IRefreshTokenGenerator, CurrencyOptions, DefaultCurrency, AuthService, DependencyInjection

### Community 22 - "Auth & Customer Test Imports"
Cohesion: 0.38
Nodes (3): BankingFundTransfer.IntegrationTests.Auth, BankingFundTransfer.Application.DTOs.Auth, BankingFundTransfer.IntegrationTests.Customers

### Community 23 - "IdempotencyRequest Entity"
Cohesion: 0.11
Nodes (18): IdempotencyRequest, CreatedAtUtc, Customer, CustomerId, ExpiresAtUtc, Id, IdempotencyKey, LockedUntilUtc (+10 more)

### Community 24 - "Paged Response & Transaction Status"
Cohesion: 0.14
Nodes (10): PagedResponse, TransactionStatus, COMPLETED, FAILED, PENDING, TransactionType, DEPOSIT, OPENING_BALANCE (+2 more)

### Community 25 - "Transaction Details DTO"
Cohesion: 0.11
Nodes (18): TransactionDetailsResponse, Amount, BalanceAfter, BalanceBefore, CompletedAtUtc, CounterpartyMaskedAccountNumber, CounterpartyName, CreatedAtUtc (+10 more)

### Community 26 - "Transaction History Item DTO"
Cohesion: 0.11
Nodes (18): TransactionHistoryItemResponse, Amount, BalanceAfter, BalanceBefore, CompletedAtUtc, CounterpartyMaskedAccountNumber, CounterpartyName, CreatedAtUtc (+10 more)

### Community 27 - "AutoMapper & Query Validation"
Cohesion: 0.18
Nodes (8): BankingFundTransfer.Application.DTOs.Transactions, BankingFundTransfer.UnitTests.Transactions, BankingFundTransfer.UnitTests.Customers, BankingFundTransfer.Application.DTOs.Accounts, BankingFundTransfer.Application.Mappings, BankingFundTransfer.Application.Validators.Accounts, BankingFundTransfer.Application.Validators.Transactions, BankingFundTransfer.Application.DTOs.Customers

### Community 28 - "Account Status Enum & Listing"
Cohesion: 0.23
Nodes (6): AccountStatus, ACTIVE, CLOSED, DEBIT_FROZEN, FULL_FROZEN, PENDING_ACTIVATION

### Community 29 - "DateTime & IST Business Date"
Cohesion: 0.20
Nodes (6): IDateTimeProvider, TodayBusinessDate, UtcNow, SystemDateTimeProvider, TodayBusinessDate, UtcNow

### Community 30 - "AuditLog Entity"
Cohesion: 0.12
Nodes (16): AuditLog, ActorCustomer, ActorCustomerId, ActorType, CorrelationId, CreatedAtUtc, EntityPublicId, EntityType (+8 more)

### Community 31 - "Limit Options Validation"
Cohesion: 0.18
Nodes (8): DepositLimitOptions, MaxSingleDepositAmount, MinDepositAmount, TransferLimitOptions, BusinessTimeZoneId, DefaultDailyTransferLimitAmount, MaxSingleTransferAmount, MinTransferAmount

### Community 32 - "TransactionService & History Query"
Cohesion: 0.31
Nodes (4): TransactionHistoryQuery, TransactionService, TransactionHistoryQueryValidator, TransactionUnitTests

### Community 33 - "Password Hashing Service"
Cohesion: 0.18
Nodes (6): PasswordVerifyResult, Failed, Success, SuccessRehashNeeded, PasswordHasherService, AuthServiceTests

### Community 34 - "Account Balance DTO"
Cohesion: 0.13
Nodes (12): AccountBalanceResponse, AccountId, AsOfUtc, AvailableBalance, BusinessDateIst, Currency, DailyRemainingAmount, DailyTransferLimitAmount (+4 more)

### Community 35 - "Domain Helpers & Deposit Validators"
Cohesion: 0.18
Nodes (6): BankingFundTransfer.Domain.Helpers, BankingFundTransfer.IntegrationTests.Observability, BankingFundTransfer.Domain.Exceptions, BankingFundTransfer.UnitTests.Deposits, BankingFundTransfer.Application.Validators.Deposits, BankingFundTransfer.Application.DTOs.Deposits

### Community 36 - "EF Core Fluent Configurations"
Cohesion: 0.20
Nodes (6): AccountConfiguration, AuditLogConfiguration, CustomerConfiguration, RefreshTokenConfiguration, TransactionConfiguration, TransactionEntryConfiguration

### Community 37 - "Auth FluentValidation Validators"
Cohesion: 0.28
Nodes (5): BankingFundTransfer.Application.Validators.Auth, LoginRequestValidator, LogoutRequestValidator, RefreshTokenRequestValidator, RegisterRequestValidator

### Community 38 - "Auth Integration Test Factory"
Cohesion: 0.17
Nodes (10): AuthEndpointsTests, AuthTestFactory, InMemoryAuthStore, Accounts, AuditLogs, Customers, NextAccountId, NextCustomerId (+2 more)

### Community 39 - "JWT Token Service & Options"
Cohesion: 0.21
Nodes (8): JwtOptions, AccessTokenExpiryMinutes, Audience, Issuer, RefreshTokenExpiryDays, SigningKey, JwtTokenService, SecurityServicesTests

### Community 40 - "Account Details DTO"
Cohesion: 0.15
Nodes (13): AccountDetailsResponse, AccountId, AccountNumber, AccountType, AvailableBalance, BusinessDateIst, CreatedAtUtc, Currency (+5 more)

### Community 42 - "API NuGet Packages"
Cohesion: 0.17
Nodes (11): Asp.Versioning.Mvc (8.1.0), Asp.Versioning.Mvc.ApiExplorer (8.1.0), Microsoft.AspNetCore.Authentication.JwtBearer (8.0.13), Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore (8.0.13), Serilog.AspNetCore (8.0.3), Serilog.Enrichers.Environment (3.0.1), Serilog.Enrichers.Thread (4.0.0), Swashbuckle.AspNetCore (6.6.2) (+3 more)

### Community 43 - "Infrastructure NuGet Packages"
Cohesion: 0.17
Nodes (11): Microsoft.EntityFrameworkCore (8.0.13), Microsoft.EntityFrameworkCore.Relational (8.0.13), Microsoft.Extensions.Configuration.Abstractions (8.0.0), Microsoft.Extensions.Identity.Core (8.0.13), Microsoft.Extensions.Options.ConfigurationExtensions (8.0.0), Microsoft.Extensions.Options.DataAnnotations (8.0.0), Pomelo.EntityFrameworkCore.MySql (8.0.3), System.IdentityModel.Tokens.Jwt (7.1.2) (+3 more)

### Community 44 - "AccountService & List Query"
Cohesion: 0.38
Nodes (4): AccountListQuery, AccountService, IAccountService, AccountListQueryValidator

### Community 45 - "Result & Error Pattern"
Cohesion: 0.20
Nodes (5): Result, Error, IsSuccess, Value, IAuthService

### Community 46 - "DailyTransferLimit Entity"
Cohesion: 0.18
Nodes (10): DailyTransferLimit, Account, AccountId, Id, TotalTransferredAmount, TransferCount, TransferDateLocal, UpdatedAtUtc (+2 more)

### Community 47 - "Account Summary DTO"
Cohesion: 0.18
Nodes (8): AccountSummaryResponse, AccountId, AccountType, AvailableBalance, Currency, MaskedAccountNumber, Status, CustomerAccountTests

### Community 49 - "Integration Test Factories"
Cohesion: 0.27
Nodes (8): Program, TestFactory, TestFactory, Executor, TestFactory, Store, TestFactory, Executor

### Community 51 - "CurrentUser HTTP Context Service"
Cohesion: 0.22
Nodes (7): CurrentUserService, CorrelationId, CustomerPublicId, IpAddress, IsAuthenticated, Role, UserAgent

### Community 52 - "Rate Limiting Settings"
Cohesion: 0.22
Nodes (9): RateLimitingSettings, AuthPermitLimit, AuthWindowSeconds, DepositPermitLimit, DepositWindowSeconds, GlobalPermitLimit, GlobalWindowSeconds, TransferPermitLimit (+1 more)

### Community 54 - "In-Memory Test Store A"
Cohesion: 0.22
Nodes (9): InMemoryStore, Accounts, AuditLogs, Customers, NextAccountId, NextCustomerId, NextRefreshId, RefreshTokens (+1 more)

### Community 55 - "Application NuGet Packages"
Cohesion: 0.25
Nodes (7): AutoMapper (13.0.1), FluentValidation (11.11.0), FluentValidation.DependencyInjectionExtensions (11.11.0), Microsoft.Extensions.Logging.Abstractions (8.0.2), Microsoft.Extensions.Options (8.0.2), net8.0, Microsoft.NET.Sdk

### Community 56 - "IntegrationTests NuGet Packages"
Cohesion: 0.25
Nodes (7): Microsoft.AspNetCore.Mvc.Testing (8.0.13), net8.0, FluentAssertions (6.12.2), Microsoft.NET.Test.Sdk (17.12.0), xunit (2.9.2), xunit.runner.visualstudio (2.8.2), Microsoft.NET.Sdk

### Community 57 - "UnitTests NuGet Packages"
Cohesion: 0.25
Nodes (7): NSubstitute (5.3.0), net8.0, FluentAssertions (6.12.2), Microsoft.NET.Test.Sdk (17.12.0), xunit (2.9.2), xunit.runner.visualstudio (2.8.2), Microsoft.NET.Sdk

### Community 58 - "In-Memory Test Store B"
Cohesion: 0.25
Nodes (8): InMemoryStore, Accounts, AuditLogs, Customers, NextAccountId, NextCustomerId, NextRefreshId, RefreshTokens

### Community 59 - "In-Memory Test Store C"
Cohesion: 0.25
Nodes (8): InMemoryStore, Accounts, AuditLogs, Customers, NextAccountId, NextCustomerId, NextRefreshId, RefreshTokens

### Community 60 - "MySQL Test Skip Attributes"
Cohesion: 0.29
Nodes (3): RequiresMySqlFactAttribute, RequiresMySqlFactAttribute, RequiresMySqlFactAttribute

### Community 68 - "AuditActorType Enum"
Cohesion: 0.40
Nodes (4): AuditActorType, ADMIN, CUSTOMER, SYSTEM

### Community 69 - "CustomerStatus Enum"
Cohesion: 0.40
Nodes (4): CustomerStatus, ACTIVE, CLOSED, SUSPENDED

### Community 70 - "IdempotencyStatus Enum"
Cohesion: 0.40
Nodes (4): IdempotencyStatus, COMPLETED, FAILED, PROCESSING

### Community 72 - "AccountType Enum"
Cohesion: 0.50
Nodes (3): AccountType, CHECKING, SAVINGS

### Community 73 - "AuditOutcome Enum"
Cohesion: 0.50
Nodes (3): AuditOutcome, FAILURE, SUCCESS

### Community 74 - "EntryType Enum"
Cohesion: 0.50
Nodes (3): EntryType, CREDIT, DEBIT

## Knowledge Gaps
- **359 isolated node(s):** `net8.0`, `Asp.Versioning.Mvc (8.1.0)`, `Asp.Versioning.Mvc.ApiExplorer (8.1.0)`, `Microsoft.AspNetCore.Authentication.JwtBearer (8.0.13)`, `Microsoft.EntityFrameworkCore.Design (8.0.13)` (+354 more)
  These have ≤1 connection - possible missing edges or undocumented components. (Counts symbols only; 472 node(s) total have ≤1 connection when file, concept and rationale nodes are included.)
- **12 thin communities (<3 nodes) omitted from report** — run `graphify query` to explore isolated nodes.

## Suggested Questions
_Questions this graph is uniquely positioned to answer:_

- **Why does `Customer` connect `Customer Repository & Service` to `Deposit & Current User Contracts`, `Transfer & Idempotency Execution`, `Account & Customer Repositories`, `Repository Interfaces & Test Fixtures`, `Refresh Token Entity & Repository`, `Domain Entities & EF Configs`, `BankingDbContext & Design Factory`, `Transaction Entity Model`, `Unit of Work Transactions`, `Account Entity & Freeze Rules`, `Auth DTO Contracts`, `Security Service Interfaces`, `IdempotencyRequest Entity`, `AuditLog Entity`, `Password Hashing Service`, `Account Balance DTO`, `EF Core Fluent Configurations`, `Auth Integration Test Factory`, `JWT Token Service & Options`, `Observability & Logout Tests`, `Refresh Token Rotation & Hashing`, `In-Memory Test Store A`, `In-Memory Test Store B`, `In-Memory Test Store C`, `CustomerStatus Enum`, `Development Database Seeder`?**
  _High betweenness centrality (0.064) - this node is a cross-community bridge._
- **Are the 16 inferred relationships involving `Customer` (e.g. with `AuthService.RegisterAsync()` and `DatabaseSeeder.SeedDevelopmentDataAsync()`) actually correct?**
  _`Customer` has 16 INFERRED edges - model-reasoned connections that need verification._
- **What connects `net8.0`, `Asp.Versioning.Mvc (8.1.0)`, `Asp.Versioning.Mvc.ApiExplorer (8.1.0)` to the rest of the system?**
  _359 weakly-connected nodes found - possible documentation gaps or missing edges._
- **Should `Deposit & Current User Contracts` be split into smaller, more focused modules?**
  _Cohesion score 0.06052093973442288 - nodes in this community are weakly interconnected._
- **Why does `Account` connect `Account Entity & Freeze Rules` to `Deposit & Current User Contracts`, `Transfer & Idempotency Execution`, `Customer Repository & Service`, `Account & Customer Repositories`, `Repository Interfaces & Test Fixtures`, `Domain Entities & EF Configs`, `BankingDbContext & Design Factory`, `Transaction Entity Model`, `Unit of Work Transactions`, `TransactionEntry Ledger Entity`, `Auth DTO Contracts`, `Account Status Enum & Listing`, `TransactionService & History Query`, `Password Hashing Service`, `Account Balance DTO`, `EF Core Fluent Configurations`, `Auth Integration Test Factory`, `AccountService & List Query`, `DailyTransferLimit Entity`, `Account Summary DTO`, `In-Memory Test Store A`, `In-Memory Test Store B`, `In-Memory Test Store C`, `Development Database Seeder`, `AccountType Enum`?**
  _High betweenness centrality (0.061) - this node is a cross-community bridge._
- **Are the 10 inferred relationships involving `Account` (e.g. with `AuthService.RegisterAsync()` and `DatabaseSeeder.SeedDevelopmentDataAsync()`) actually correct?**
  _`Account` has 10 INFERRED edges - model-reasoned connections that need verification._
- **Should `Transfer & Idempotency Execution` be split into smaller, more focused modules?**
  _Cohesion score 0.07588075880758807 - nodes in this community are weakly interconnected._