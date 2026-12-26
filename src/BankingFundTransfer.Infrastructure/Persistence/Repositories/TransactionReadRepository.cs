using BankingFundTransfer.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BankingFundTransfer.Infrastructure.Persistence.Repositories;

public sealed class TransactionReadRepository : ITransactionReadRepository
{
    private readonly BankingDbContext _dbContext;

    public TransactionReadRepository(BankingDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<(IReadOnlyList<TransactionReadProjection> Items, int TotalCount)>
        GetAccountTransactionsAsNoTrackingAsync(
            TransactionHistoryFilter filter,
            CancellationToken cancellationToken = default)
    {
        var query = _dbContext.Transactions
            .AsNoTracking()
            .Where(t => t.SourceAccountId == filter.AccountId || t.DestinationAccountId == filter.AccountId);

        if (filter.StartDateUtc.HasValue)
        {
            query = query.Where(t => t.InitiatedAtUtc >= filter.StartDateUtc.Value);
        }

        if (filter.EndDateUtc.HasValue)
        {
            query = query.Where(t => t.InitiatedAtUtc <= filter.EndDateUtc.Value);
        }

        if (filter.TransactionType.HasValue)
        {
            query = query.Where(t => t.TransactionType == filter.TransactionType.Value);
        }

        if (filter.Status.HasValue)
        {
            query = query.Where(t => t.Status == filter.Status.Value);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        if (totalCount == 0)
        {
            return (Array.Empty<TransactionReadProjection>(), 0);
        }

        var accountId = filter.AccountId;
        var skip = (filter.PageNumber - 1) * filter.PageSize;

        var items = await query
            .OrderByDescending(t => t.InitiatedAtUtc)
            .ThenByDescending(t => t.Id)
            .Skip(skip)
            .Take(filter.PageSize)
            .Select(t => new TransactionReadProjection(
                t.PublicId,
                t.ReferenceNumber,
                t.TransactionType,
                t.Status,
                t.SourceAccountId == accountId ? "DEBIT" : "CREDIT",
                t.Amount,
                t.Currency,
                t.Description,
                t.SourceAccountId == accountId
                    ? t.DestinationAccount.Customer.FullName
                    : (t.SourceAccount != null ? t.SourceAccount.Customer.FullName : null),
                t.SourceAccountId == accountId
                    ? t.DestinationAccount.AccountNumber
                    : (t.SourceAccount != null ? t.SourceAccount.AccountNumber : null),
                t.Entries
                    .Where(e => e.AccountId == accountId)
                    .Select(e => (decimal?)e.BalanceBefore)
                    .FirstOrDefault(),
                t.Entries
                    .Where(e => e.AccountId == accountId)
                    .Select(e => (decimal?)e.BalanceAfter)
                    .FirstOrDefault(),
                t.FailureReason,
                t.InitiatedAtUtc,
                t.CompletedAtUtc,
                t.DepositChannel,
                t.ExternalReference))
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<TransactionReadProjection?> GetOwnedTransactionDetailsAsNoTrackingAsync(
        Guid customerPublicId,
        Guid transactionPublicId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.Transactions
            .AsNoTracking()
            .Where(t => t.PublicId == transactionPublicId &&
                        ((t.SourceAccount != null && t.SourceAccount.Customer.PublicId == customerPublicId) ||
                         t.DestinationAccount.Customer.PublicId == customerPublicId))
            .Select(t => new TransactionReadProjection(
                t.PublicId,
                t.ReferenceNumber,
                t.TransactionType,
                t.Status,
                t.SourceAccount != null && t.SourceAccount.Customer.PublicId == customerPublicId
                    ? "DEBIT"
                    : "CREDIT",
                t.Amount,
                t.Currency,
                t.Description,
                t.SourceAccount != null && t.SourceAccount.Customer.PublicId == customerPublicId
                    ? t.DestinationAccount.Customer.FullName
                    : (t.SourceAccount != null ? t.SourceAccount.Customer.FullName : null),
                t.SourceAccount != null && t.SourceAccount.Customer.PublicId == customerPublicId
                    ? t.DestinationAccount.AccountNumber
                    : (t.SourceAccount != null ? t.SourceAccount.AccountNumber : null),
                t.Entries
                    .Where(e => e.Account.Customer.PublicId == customerPublicId &&
                                ((t.SourceAccount != null && t.SourceAccount.Customer.PublicId == customerPublicId && e.AccountId == t.SourceAccountId) ||
                                 (!(t.SourceAccount != null && t.SourceAccount.Customer.PublicId == customerPublicId) && e.AccountId == t.DestinationAccountId)))
                    .Select(e => (decimal?)e.BalanceBefore)
                    .FirstOrDefault(),
                t.Entries
                    .Where(e => e.Account.Customer.PublicId == customerPublicId &&
                                ((t.SourceAccount != null && t.SourceAccount.Customer.PublicId == customerPublicId && e.AccountId == t.SourceAccountId) ||
                                 (!(t.SourceAccount != null && t.SourceAccount.Customer.PublicId == customerPublicId) && e.AccountId == t.DestinationAccountId)))
                    .Select(e => (decimal?)e.BalanceAfter)
                    .FirstOrDefault(),
                t.FailureReason,
                t.InitiatedAtUtc,
                t.CompletedAtUtc,
                t.DepositChannel,
                t.ExternalReference))
            .FirstOrDefaultAsync(cancellationToken);
    }
}
