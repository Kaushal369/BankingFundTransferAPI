using System.Security.Cryptography;
using System.Text.Json;
using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.Common.Models;
using BankingFundTransfer.Application.Common.Options;
using BankingFundTransfer.Application.DTOs.Auth;
using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using BankingFundTransfer.Domain.Helpers;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Options;

namespace BankingFundTransfer.Application.Services;

public sealed class AuthService : IAuthService
{
    private const int MaxAccountNumberAttempts = 10;

    private readonly ICustomerRepository _customerRepository;
    private readonly IAccountRepository _accountRepository;
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPasswordHasherService _passwordHasher;
    private readonly IJwtTokenService _jwtTokenService;
    private readonly IRefreshTokenGenerator _refreshTokenGenerator;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly ICurrentUser _currentUser;
    private readonly CurrencyOptions _currencyOptions;
    private readonly TransferLimitOptions _limitOptions;
    private readonly JwtOptions _jwtOptions;
    private readonly IValidator<RegisterRequest> _registerValidator;
    private readonly IValidator<LoginRequest> _loginValidator;
    private readonly IValidator<RefreshTokenRequest> _refreshValidator;
    private readonly IValidator<LogoutRequest> _logoutValidator;

    public AuthService(
        ICustomerRepository customerRepository,
        IAccountRepository accountRepository,
        IRefreshTokenRepository refreshTokenRepository,
        IAuditLogRepository auditLogRepository,
        IUnitOfWork unitOfWork,
        IPasswordHasherService passwordHasher,
        IJwtTokenService jwtTokenService,
        IRefreshTokenGenerator refreshTokenGenerator,
        IDateTimeProvider dateTimeProvider,
        ICurrentUser currentUser,
        IOptions<CurrencyOptions> currencyOptions,
        IOptions<TransferLimitOptions> limitOptions,
        IOptions<JwtOptions> jwtOptions,
        IValidator<RegisterRequest> registerValidator,
        IValidator<LoginRequest> loginValidator,
        IValidator<RefreshTokenRequest> refreshValidator,
        IValidator<LogoutRequest> logoutValidator)
    {
        _customerRepository = customerRepository;
        _accountRepository = accountRepository;
        _refreshTokenRepository = refreshTokenRepository;
        _auditLogRepository = auditLogRepository;
        _unitOfWork = unitOfWork;
        _passwordHasher = passwordHasher;
        _jwtTokenService = jwtTokenService;
        _refreshTokenGenerator = refreshTokenGenerator;
        _dateTimeProvider = dateTimeProvider;
        _currentUser = currentUser;
        _currencyOptions = currencyOptions.Value;
        _limitOptions = limitOptions.Value;
        _jwtOptions = jwtOptions.Value;
        _registerValidator = registerValidator;
        _loginValidator = loginValidator;
        _refreshValidator = refreshValidator;
        _logoutValidator = logoutValidator;
    }

    public async Task<Result<RegisterResponse>> RegisterAsync(
        RegisterRequest request,
        CancellationToken cancellationToken = default)
    {
        var validation = await _registerValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return Result<RegisterResponse>.Failure(ToValidationError(validation));
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var normalizedPhone = request.PhoneNumber.Trim();
        var fullName = request.FullName.Trim();

        if (await _customerRepository.ExistsByEmailAsync(normalizedEmail, cancellationToken))
        {
            return Result<RegisterResponse>.Failure(
                new AppError(409, "EMAIL_ALREADY_REGISTERED", "An account with this email address already exists."));
        }

        if (await _customerRepository.ExistsByPhoneNumberAsync(normalizedPhone, cancellationToken))
        {
            return Result<RegisterResponse>.Failure(
                new AppError(409, "PHONE_ALREADY_REGISTERED", "An account with this phone number already exists."));
        }

        var accountNumber = await GenerateUniqueAccountNumberAsync(cancellationToken);
        var nowUtc = _dateTimeProvider.UtcNow;

        var customer = new Customer
        {
            PublicId = Guid.NewGuid(),
            FullName = fullName,
            Email = normalizedEmail,
            PhoneNumber = normalizedPhone,
            Role = CustomerRole.CUSTOMER,
            Status = CustomerStatus.ACTIVE,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };
        customer.PasswordHash = _passwordHasher.HashPassword(customer, request.Password);

        // New customer accounts always start at 0.00 balance (approved rule BR-05 / BR-06).
        var defaultAccount = new Account
        {
            PublicId = Guid.NewGuid(),
            AccountNumber = accountNumber,
            AccountType = AccountType.SAVINGS,
            Currency = _currencyOptions.DefaultCurrency,
            AvailableBalance = 0.00m,
            DailyTransferLimitAmount = _limitOptions.DefaultDailyTransferLimitAmount,
            Status = AccountStatus.ACTIVE,
            Version = 1,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await _customerRepository.AddAsync(customer, ct);
            await _unitOfWork.SaveChangesAsync(ct);

            defaultAccount.CustomerId = customer.Id;
            await _accountRepository.AddAsync(defaultAccount, ct);
            await _unitOfWork.SaveChangesAsync(ct);

            await _auditLogRepository.AddAsync(CreateAuditLog(
                eventType: "CUSTOMER_REGISTERED",
                entityType: "Customer",
                entityPublicId: customer.PublicId.ToString("D"),
                actorCustomerId: customer.Id,
                actorType: AuditActorType.CUSTOMER,
                outcome: AuditOutcome.SUCCESS,
                metadata: new { status = customer.Status.ToString() },
                nowUtc: nowUtc), ct);

            await _auditLogRepository.AddAsync(CreateAuditLog(
                eventType: "ACCOUNT_CREATED",
                entityType: "Account",
                entityPublicId: defaultAccount.PublicId.ToString("D"),
                actorCustomerId: customer.Id,
                actorType: AuditActorType.SYSTEM,
                outcome: AuditOutcome.SUCCESS,
                metadata: new
                {
                    source = "registration_default",
                    accountType = defaultAccount.AccountType.ToString(),
                    currency = defaultAccount.Currency,
                    maskedAccountNumber = AccountNumberMasker.Mask(defaultAccount.AccountNumber)
                },
                nowUtc: nowUtc), ct);

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        var response = new RegisterResponse(
            customer.PublicId,
            customer.FullName,
            customer.Email,
            customer.PhoneNumber,
            customer.Status.ToString(),
            customer.CreatedAtUtc,
            new DefaultAccountSummaryDto(
                defaultAccount.PublicId,
                AccountNumberMasker.Mask(defaultAccount.AccountNumber),
                defaultAccount.AccountType.ToString(),
                defaultAccount.Currency,
                defaultAccount.Status.ToString()));

        return Result<RegisterResponse>.Success(response);
    }

    public async Task<Result<AuthTokenResponse>> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default)
    {
        var validation = await _loginValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return Result<AuthTokenResponse>.Failure(ToValidationError(validation));
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var nowUtc = _dateTimeProvider.UtcNow;
        var customer = await _customerRepository.GetByEmailAsync(normalizedEmail, cancellationToken);

        if (customer is null)
        {
            await _auditLogRepository.AddAsync(CreateAuditLog(
                eventType: "LOGIN_FAILED",
                entityType: "Customer",
                entityPublicId: null,
                actorCustomerId: null,
                actorType: AuditActorType.CUSTOMER,
                outcome: AuditOutcome.FAILURE,
                metadata: new { reason = "invalid_credentials" },
                nowUtc: nowUtc), cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return Result<AuthTokenResponse>.Failure(
                new AppError(401, "INVALID_CREDENTIALS", "Invalid email or password."));
        }

        var verifyResult = _passwordHasher.VerifyPassword(customer, customer.PasswordHash, request.Password);
        if (verifyResult == PasswordVerifyResult.Failed)
        {
            await _auditLogRepository.AddAsync(CreateAuditLog(
                eventType: "LOGIN_FAILED",
                entityType: "Customer",
                entityPublicId: customer.PublicId.ToString("D"),
                actorCustomerId: customer.Id,
                actorType: AuditActorType.CUSTOMER,
                outcome: AuditOutcome.FAILURE,
                metadata: new { reason = "invalid_credentials" },
                nowUtc: nowUtc), cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return Result<AuthTokenResponse>.Failure(
                new AppError(401, "INVALID_CREDENTIALS", "Invalid email or password."));
        }

        if (customer.Status != CustomerStatus.ACTIVE)
        {
            await _auditLogRepository.AddAsync(CreateAuditLog(
                eventType: "LOGIN_FAILED",
                entityType: "Customer",
                entityPublicId: customer.PublicId.ToString("D"),
                actorCustomerId: customer.Id,
                actorType: AuditActorType.CUSTOMER,
                outcome: AuditOutcome.FAILURE,
                metadata: new { reason = "customer_inactive", status = customer.Status.ToString() },
                nowUtc: nowUtc), cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return Result<AuthTokenResponse>.Failure(
                new AppError(403, "CUSTOMER_INACTIVE", "Customer account is not active."));
        }

        if (verifyResult == PasswordVerifyResult.SuccessRehashNeeded)
        {
            customer.PasswordHash = _passwordHasher.HashPassword(customer, request.Password);
            customer.UpdatedAtUtc = nowUtc;
        }

        var tokenFamilyId = Guid.NewGuid();
        var rawRefreshToken = _refreshTokenGenerator.GenerateToken();
        var refreshTokenHash = _refreshTokenGenerator.HashToken(rawRefreshToken);

        var refreshTokenEntity = new RefreshToken
        {
            CustomerId = customer.Id,
            TokenFamilyId = tokenFamilyId,
            TokenHash = refreshTokenHash,
            ExpiresAtUtc = nowUtc.AddDays(_jwtOptions.RefreshTokenExpiryDays),
            CreatedByIp = Truncate(_currentUser.IpAddress, 64),
            UserAgent = Truncate(_currentUser.UserAgent, 256),
            CreatedAtUtc = nowUtc
        };

        await _refreshTokenRepository.AddAsync(refreshTokenEntity, cancellationToken);
        await _auditLogRepository.AddAsync(CreateAuditLog(
            eventType: "LOGIN_SUCCEEDED",
            entityType: "Customer",
            entityPublicId: customer.PublicId.ToString("D"),
            actorCustomerId: customer.Id,
            actorType: AuditActorType.CUSTOMER,
            outcome: AuditOutcome.SUCCESS,
            metadata: new { tokenFamilyId = tokenFamilyId.ToString("D") },
            nowUtc: nowUtc), cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var (accessToken, expiresInSeconds, _) = _jwtTokenService.GenerateAccessToken(customer);

        return Result<AuthTokenResponse>.Success(
            new AuthTokenResponse(accessToken, expiresInSeconds, rawRefreshToken));
    }

    public async Task<Result<AuthTokenResponse>> RefreshTokenAsync(
        RefreshTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        var validation = await _refreshValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return Result<AuthTokenResponse>.Failure(ToValidationError(validation));
        }

        var nowUtc = _dateTimeProvider.UtcNow;
        var tokenHash = _refreshTokenGenerator.HashToken(request.RefreshToken);
        var existingToken = await _refreshTokenRepository.GetByHashWithCustomerAsync(tokenHash, cancellationToken);

        if (existingToken is null)
        {
            await _auditLogRepository.AddAsync(CreateAuditLog(
                eventType: "REFRESH_TOKEN_FAILED",
                entityType: "RefreshToken",
                entityPublicId: null,
                actorCustomerId: null,
                actorType: AuditActorType.CUSTOMER,
                outcome: AuditOutcome.FAILURE,
                metadata: new { reason = "token_not_found" },
                nowUtc: nowUtc), cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return Result<AuthTokenResponse>.Failure(
                new AppError(401, "INVALID_REFRESH_TOKEN", "Invalid refresh token."));
        }

        // Reuse detection: if an already-revoked token is replayed, revoke the entire token family.
        if (existingToken.RevokedAtUtc.HasValue)
        {
            var activeFamilyTokens = await _refreshTokenRepository.GetActiveByFamilyAsync(
                existingToken.TokenFamilyId,
                cancellationToken);

            foreach (var familyToken in activeFamilyTokens)
            {
                familyToken.RevokedAtUtc = nowUtc;
            }

            await _auditLogRepository.AddAsync(CreateAuditLog(
                eventType: "REFRESH_TOKEN_REUSE_DETECTED",
                entityType: "RefreshToken",
                entityPublicId: existingToken.TokenFamilyId.ToString("D"),
                actorCustomerId: existingToken.CustomerId,
                actorType: AuditActorType.CUSTOMER,
                outcome: AuditOutcome.FAILURE,
                metadata: new
                {
                    tokenFamilyId = existingToken.TokenFamilyId.ToString("D"),
                    revokedCount = activeFamilyTokens.Count
                },
                nowUtc: nowUtc), cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return Result<AuthTokenResponse>.Failure(
                new AppError(401, "REFRESH_TOKEN_REVOKED", "Refresh token has been revoked. Please sign in again."));
        }

        if (existingToken.ExpiresAtUtc <= nowUtc)
        {
            await _auditLogRepository.AddAsync(CreateAuditLog(
                eventType: "REFRESH_TOKEN_FAILED",
                entityType: "RefreshToken",
                entityPublicId: existingToken.TokenFamilyId.ToString("D"),
                actorCustomerId: existingToken.CustomerId,
                actorType: AuditActorType.CUSTOMER,
                outcome: AuditOutcome.FAILURE,
                metadata: new { reason = "token_expired" },
                nowUtc: nowUtc), cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return Result<AuthTokenResponse>.Failure(
                new AppError(401, "REFRESH_TOKEN_EXPIRED", "Refresh token has expired."));
        }

        var customer = existingToken.Customer;
        if (customer.Status != CustomerStatus.ACTIVE)
        {
            var activeFamilyTokens = await _refreshTokenRepository.GetActiveByFamilyAsync(
                existingToken.TokenFamilyId,
                cancellationToken);

            foreach (var familyToken in activeFamilyTokens)
            {
                familyToken.RevokedAtUtc = nowUtc;
            }

            await _auditLogRepository.AddAsync(CreateAuditLog(
                eventType: "REFRESH_TOKEN_FAILED",
                entityType: "RefreshToken",
                entityPublicId: existingToken.TokenFamilyId.ToString("D"),
                actorCustomerId: customer.Id,
                actorType: AuditActorType.CUSTOMER,
                outcome: AuditOutcome.FAILURE,
                metadata: new { reason = "customer_inactive", status = customer.Status.ToString() },
                nowUtc: nowUtc), cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return Result<AuthTokenResponse>.Failure(
                new AppError(403, "CUSTOMER_INACTIVE", "Customer account is not active."));
        }

        var newRawRefreshToken = _refreshTokenGenerator.GenerateToken();
        var newRefreshTokenHash = _refreshTokenGenerator.HashToken(newRawRefreshToken);

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            existingToken.RevokedAtUtc = nowUtc;
            existingToken.ReplacedByTokenHash = newRefreshTokenHash;

            await _refreshTokenRepository.AddAsync(new RefreshToken
            {
                CustomerId = customer.Id,
                TokenFamilyId = existingToken.TokenFamilyId,
                TokenHash = newRefreshTokenHash,
                ExpiresAtUtc = nowUtc.AddDays(_jwtOptions.RefreshTokenExpiryDays),
                CreatedByIp = Truncate(_currentUser.IpAddress, 64),
                UserAgent = Truncate(_currentUser.UserAgent, 256),
                CreatedAtUtc = nowUtc
            }, ct);

            await _auditLogRepository.AddAsync(CreateAuditLog(
                eventType: "REFRESH_TOKEN_ROTATED",
                entityType: "RefreshToken",
                entityPublicId: existingToken.TokenFamilyId.ToString("D"),
                actorCustomerId: customer.Id,
                actorType: AuditActorType.CUSTOMER,
                outcome: AuditOutcome.SUCCESS,
                metadata: new { tokenFamilyId = existingToken.TokenFamilyId.ToString("D") },
                nowUtc: nowUtc), ct);

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        var (accessToken, expiresInSeconds, _) = _jwtTokenService.GenerateAccessToken(customer);

        return Result<AuthTokenResponse>.Success(
            new AuthTokenResponse(accessToken, expiresInSeconds, newRawRefreshToken));
    }

    public async Task<Result<bool>> LogoutAsync(
        LogoutRequest request,
        CancellationToken cancellationToken = default)
    {
        var validation = await _logoutValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return Result<bool>.Failure(ToValidationError(validation));
        }

        if (!_currentUser.IsAuthenticated || !_currentUser.CustomerPublicId.HasValue)
        {
            return Result<bool>.Failure(
                new AppError(401, "UNAUTHORIZED", "Authentication is required."));
        }

        var nowUtc = _dateTimeProvider.UtcNow;
        var tokenHash = _refreshTokenGenerator.HashToken(request.RefreshToken);
        var existingToken = await _refreshTokenRepository.GetByHashWithCustomerAsync(tokenHash, cancellationToken);

        if (existingToken is null)
        {
            return Result<bool>.Success(true);
        }

        if (existingToken.Customer.PublicId != _currentUser.CustomerPublicId.Value)
        {
            return Result<bool>.Failure(
                new AppError(403, "FORBIDDEN", "Cannot revoke a refresh token belonging to another customer."));
        }

        if (!existingToken.RevokedAtUtc.HasValue)
        {
            existingToken.RevokedAtUtc = nowUtc;

            await _auditLogRepository.AddAsync(CreateAuditLog(
                eventType: "LOGOUT",
                entityType: "RefreshToken",
                entityPublicId: existingToken.TokenFamilyId.ToString("D"),
                actorCustomerId: existingToken.CustomerId,
                actorType: AuditActorType.CUSTOMER,
                outcome: AuditOutcome.SUCCESS,
                metadata: new { tokenFamilyId = existingToken.TokenFamilyId.ToString("D") },
                nowUtc: nowUtc), cancellationToken);

            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return Result<bool>.Success(true);
    }

    private async Task<string> GenerateUniqueAccountNumberAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < MaxAccountNumberAttempts; attempt++)
        {
            // 16-digit numeric account number prefixed with '10' for readable retail format.
            var suffix = RandomNumberGenerator.GetInt32(0, 1_000_000_000).ToString("D9")
                         + RandomNumberGenerator.GetInt32(0, 100_000).ToString("D5");
            var candidate = string.Concat("10", suffix);

            if (!await _accountRepository.ExistsByAccountNumberAsync(candidate, cancellationToken))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Unable to generate a unique account number.");
    }

    private AuditLog CreateAuditLog(
        string eventType,
        string entityType,
        string? entityPublicId,
        ulong? actorCustomerId,
        AuditActorType actorType,
        AuditOutcome outcome,
        object? metadata,
        DateTime nowUtc)
    {
        return new AuditLog
        {
            PublicId = Guid.NewGuid(),
            EventType = eventType,
            EntityType = entityType,
            EntityPublicId = entityPublicId,
            ActorCustomerId = actorCustomerId,
            ActorType = actorType,
            Outcome = outcome,
            IpAddress = Truncate(_currentUser.IpAddress, 64),
            UserAgent = Truncate(_currentUser.UserAgent, 256),
            CorrelationId = Truncate(_currentUser.CorrelationId, 64),
            Metadata = metadata is null ? null : JsonSerializer.Serialize(metadata),
            CreatedAtUtc = nowUtc
        };
    }

    private static AppError ToValidationError(ValidationResult validation)
    {
        var errors = validation.Errors
            .GroupBy(e => e.PropertyName)
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());

        return new AppError(400, "VALIDATION_ERROR", "One or more validation errors occurred.", errors);
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
