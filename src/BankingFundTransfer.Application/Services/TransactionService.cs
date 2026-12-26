using AutoMapper;
using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.Common.Models;
using BankingFundTransfer.Application.DTOs.Transactions;
using BankingFundTransfer.Domain.Enums;
using FluentValidation;

namespace BankingFundTransfer.Application.Services;

public interface ITransactionService
{
    Task<Result<PagedResponse<TransactionHistoryItemResponse>>> GetAccountTransactionsAsync(
        Guid accountPublicId,
        TransactionHistoryQuery query,
        CancellationToken cancellationToken = default);

    Task<Result<TransactionDetailsResponse>> GetTransactionDetailsAsync(
        Guid transactionPublicId,
        CancellationToken cancellationToken = default);
}

public sealed class TransactionService : ITransactionService
{
    private readonly IAccountRepository _accountRepository;
    private readonly ITransactionReadRepository _transactionReadRepository;
    private readonly ICurrentUser _currentUser;
    private readonly IMapper _mapper;
    private readonly IValidator<TransactionHistoryQuery> _queryValidator;

    public TransactionService(
        IAccountRepository accountRepository,
        ITransactionReadRepository transactionReadRepository,
        ICurrentUser currentUser,
        IMapper mapper,
        IValidator<TransactionHistoryQuery> queryValidator)
    {
        _accountRepository = accountRepository;
        _transactionReadRepository = transactionReadRepository;
        _currentUser = currentUser;
        _mapper = mapper;
        _queryValidator = queryValidator;
    }

    public async Task<Result<PagedResponse<TransactionHistoryItemResponse>>> GetAccountTransactionsAsync(
        Guid accountPublicId,
        TransactionHistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated || !_currentUser.CustomerPublicId.HasValue)
        {
            return Result<PagedResponse<TransactionHistoryItemResponse>>.Failure(
                new AppError(401, "UNAUTHORIZED", "Authentication is required."));
        }

        var validation = await _queryValidator.ValidateAsync(query, cancellationToken);
        if (!validation.IsValid)
        {
            var errors = validation.Errors
                .GroupBy(e => e.PropertyName)
                .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());

            return Result<PagedResponse<TransactionHistoryItemResponse>>.Failure(
                new AppError(400, "VALIDATION_ERROR", "One or more validation errors occurred.", errors));
        }

        // Verify caller owns the requested account (404 for both missing and unowned).
        var account = await _accountRepository.GetOwnedByPublicIdAsNoTrackingAsync(
            _currentUser.CustomerPublicId.Value,
            accountPublicId,
            cancellationToken);

        if (account is null)
        {
            return Result<PagedResponse<TransactionHistoryItemResponse>>.Failure(
                new AppError(404, "ACCOUNT_NOT_FOUND", "Account was not found."));
        }

        TransactionType? typeFilter = string.IsNullOrWhiteSpace(query.TransactionType)
            ? null
            : Enum.Parse<TransactionType>(query.TransactionType.Trim(), ignoreCase: true);

        TransactionStatus? statusFilter = string.IsNullOrWhiteSpace(query.Status)
            ? null
            : Enum.Parse<TransactionStatus>(query.Status.Trim(), ignoreCase: true);

        var startUtc = query.StartDate.HasValue
            ? DateTime.SpecifyKind(query.StartDate.Value.ToUniversalTime(), DateTimeKind.Utc)
            : (DateTime?)null;

        var endUtc = query.EndDate.HasValue
            ? DateTime.SpecifyKind(query.EndDate.Value.ToUniversalTime(), DateTimeKind.Utc)
            : (DateTime?)null;

        var filter = new TransactionHistoryFilter(
            account.Id,
            query.PageNumber,
            query.PageSize,
            startUtc,
            endUtc,
            typeFilter,
            statusFilter);

        var (items, totalCount) = await _transactionReadRepository.GetAccountTransactionsAsNoTrackingAsync(
            filter,
            cancellationToken);

        var totalPages = totalCount == 0
            ? 0
            : (int)Math.Ceiling(totalCount / (double)query.PageSize);

        var response = new PagedResponse<TransactionHistoryItemResponse>(
            Items: _mapper.Map<List<TransactionHistoryItemResponse>>(items),
            PageNumber: query.PageNumber,
            PageSize: query.PageSize,
            TotalCount: totalCount,
            TotalPages: totalPages,
            HasPreviousPage: query.PageNumber > 1 && totalPages > 0,
            HasNextPage: query.PageNumber < totalPages);

        return Result<PagedResponse<TransactionHistoryItemResponse>>.Success(response);
    }

    public async Task<Result<TransactionDetailsResponse>> GetTransactionDetailsAsync(
        Guid transactionPublicId,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated || !_currentUser.CustomerPublicId.HasValue)
        {
            return Result<TransactionDetailsResponse>.Failure(
                new AppError(401, "UNAUTHORIZED", "Authentication is required."));
        }

        var projection = await _transactionReadRepository.GetOwnedTransactionDetailsAsNoTrackingAsync(
            _currentUser.CustomerPublicId.Value,
            transactionPublicId,
            cancellationToken);

        if (projection is null)
        {
            return Result<TransactionDetailsResponse>.Failure(
                new AppError(404, "TRANSACTION_NOT_FOUND", "Transaction was not found."));
        }

        return Result<TransactionDetailsResponse>.Success(
            _mapper.Map<TransactionDetailsResponse>(projection));
    }
}
