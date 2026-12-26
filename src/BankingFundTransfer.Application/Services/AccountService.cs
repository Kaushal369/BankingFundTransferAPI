using AutoMapper;
using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.Common.Models;
using BankingFundTransfer.Application.DTOs.Accounts;
using BankingFundTransfer.Domain.Enums;
using FluentValidation;

namespace BankingFundTransfer.Application.Services;

public interface IAccountService
{
    Task<Result<IReadOnlyList<AccountSummaryResponse>>> GetAccountsAsync(
        AccountListQuery query,
        CancellationToken cancellationToken = default);

    Task<Result<AccountDetailsResponse>> GetAccountDetailsAsync(
        Guid accountPublicId,
        CancellationToken cancellationToken = default);

    Task<Result<AccountBalanceResponse>> GetAccountBalanceAsync(
        Guid accountPublicId,
        CancellationToken cancellationToken = default);
}

public sealed class AccountService : IAccountService
{
    private readonly IAccountRepository _accountRepository;
    private readonly IDailyTransferLimitRepository _dailyLimitRepository;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly IMapper _mapper;
    private readonly IValidator<AccountListQuery> _queryValidator;

    public AccountService(
        IAccountRepository accountRepository,
        IDailyTransferLimitRepository dailyLimitRepository,
        ICurrentUser currentUser,
        IDateTimeProvider dateTimeProvider,
        IMapper mapper,
        IValidator<AccountListQuery> queryValidator)
    {
        _accountRepository = accountRepository;
        _dailyLimitRepository = dailyLimitRepository;
        _currentUser = currentUser;
        _dateTimeProvider = dateTimeProvider;
        _mapper = mapper;
        _queryValidator = queryValidator;
    }

    public async Task<Result<IReadOnlyList<AccountSummaryResponse>>> GetAccountsAsync(
        AccountListQuery query,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated || !_currentUser.CustomerPublicId.HasValue)
        {
            return Result<IReadOnlyList<AccountSummaryResponse>>.Failure(
                new AppError(401, "UNAUTHORIZED", "Authentication is required."));
        }

        var validation = await _queryValidator.ValidateAsync(query, cancellationToken);
        if (!validation.IsValid)
        {
            var errors = validation.Errors
                .GroupBy(e => e.PropertyName)
                .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());

            return Result<IReadOnlyList<AccountSummaryResponse>>.Failure(
                new AppError(400, "VALIDATION_ERROR", "One or more validation errors occurred.", errors));
        }

        AccountStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            statusFilter = Enum.Parse<AccountStatus>(query.Status.Trim(), ignoreCase: true);
        }

        var accounts = await _accountRepository.GetByCustomerPublicIdAsNoTrackingAsync(
            _currentUser.CustomerPublicId.Value,
            statusFilter,
            cancellationToken);

        var mapped = _mapper.Map<List<AccountSummaryResponse>>(accounts);
        return Result<IReadOnlyList<AccountSummaryResponse>>.Success(mapped);
    }

    public async Task<Result<AccountDetailsResponse>> GetAccountDetailsAsync(
        Guid accountPublicId,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated || !_currentUser.CustomerPublicId.HasValue)
        {
            return Result<AccountDetailsResponse>.Failure(
                new AppError(401, "UNAUTHORIZED", "Authentication is required."));
        }

        // Returns null for both nonexistent and unowned accounts to prevent resource enumeration.
        var account = await _accountRepository.GetOwnedByPublicIdAsNoTrackingAsync(
            _currentUser.CustomerPublicId.Value,
            accountPublicId,
            cancellationToken);

        if (account is null)
        {
            return Result<AccountDetailsResponse>.Failure(
                new AppError(404, "ACCOUNT_NOT_FOUND", "Account was not found."));
        }

        var nowUtc = _dateTimeProvider.UtcNow;
        var businessDateIst = _dateTimeProvider.ToBusinessDate(nowUtc);
        var limitResetsAtUtc = _dateTimeProvider.GetNextBusinessDayResetUtc(nowUtc);
        var dailyUsed = await _dailyLimitRepository.GetUsedAmountAsNoTrackingAsync(
            account.Id,
            businessDateIst,
            cancellationToken);
        var dailyRemaining = Math.Max(0.00m, account.DailyTransferLimitAmount - dailyUsed);

        var dto = _mapper.Map<AccountDetailsResponse>(account) with
        {
            DailyUsedAmount = dailyUsed,
            DailyRemainingAmount = dailyRemaining,
            BusinessDateIst = businessDateIst,
            LimitResetsAtUtc = limitResetsAtUtc
        };

        return Result<AccountDetailsResponse>.Success(dto);
    }

    public async Task<Result<AccountBalanceResponse>> GetAccountBalanceAsync(
        Guid accountPublicId,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated || !_currentUser.CustomerPublicId.HasValue)
        {
            return Result<AccountBalanceResponse>.Failure(
                new AppError(401, "UNAUTHORIZED", "Authentication is required."));
        }

        var account = await _accountRepository.GetOwnedByPublicIdAsNoTrackingAsync(
            _currentUser.CustomerPublicId.Value,
            accountPublicId,
            cancellationToken);

        if (account is null)
        {
            return Result<AccountBalanceResponse>.Failure(
                new AppError(404, "ACCOUNT_NOT_FOUND", "Account was not found."));
        }

        var nowUtc = _dateTimeProvider.UtcNow;
        var businessDateIst = _dateTimeProvider.ToBusinessDate(nowUtc);
        var limitResetsAtUtc = _dateTimeProvider.GetNextBusinessDayResetUtc(nowUtc);
        var dailyUsed = await _dailyLimitRepository.GetUsedAmountAsNoTrackingAsync(
            account.Id,
            businessDateIst,
            cancellationToken);
        var dailyRemaining = Math.Max(0.00m, account.DailyTransferLimitAmount - dailyUsed);

        var dto = _mapper.Map<AccountBalanceResponse>(account) with
        {
            DailyUsedAmount = dailyUsed,
            DailyRemainingAmount = dailyRemaining,
            BusinessDateIst = businessDateIst,
            LimitResetsAtUtc = limitResetsAtUtc,
            AsOfUtc = nowUtc
        };

        return Result<AccountBalanceResponse>.Success(dto);
    }
}
