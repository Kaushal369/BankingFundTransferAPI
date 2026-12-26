using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BankingFundTransfer.Infrastructure.Persistence.Repositories;

public sealed class CustomerRepository : ICustomerRepository
{
    private readonly BankingDbContext _dbContext;

    public CustomerRepository(BankingDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<Customer?> GetByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default)
        => _dbContext.Customers.FirstOrDefaultAsync(c => c.Email == normalizedEmail, cancellationToken);

    public Task<Customer?> GetByPublicIdAsync(Guid publicId, CancellationToken cancellationToken = default)
        => _dbContext.Customers.FirstOrDefaultAsync(c => c.PublicId == publicId, cancellationToken);

    public Task<Customer?> GetByPublicIdAsNoTrackingAsync(Guid publicId, CancellationToken cancellationToken = default)
        => _dbContext.Customers
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.PublicId == publicId, cancellationToken);

    public Task<bool> ExistsByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default)
        => _dbContext.Customers.AnyAsync(c => c.Email == normalizedEmail, cancellationToken);

    public Task<bool> ExistsByPhoneNumberAsync(string phoneNumber, CancellationToken cancellationToken = default)
        => _dbContext.Customers.AnyAsync(c => c.PhoneNumber == phoneNumber, cancellationToken);

    public async Task AddAsync(Customer customer, CancellationToken cancellationToken = default)
        => await _dbContext.Customers.AddAsync(customer, cancellationToken);
}

public sealed class AccountRepository : IAccountRepository
{
    private readonly BankingDbContext _dbContext;

    public AccountRepository(BankingDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<bool> ExistsByAccountNumberAsync(string accountNumber, CancellationToken cancellationToken = default)
        => _dbContext.Accounts.AnyAsync(a => a.AccountNumber == accountNumber, cancellationToken);

    public async Task<IReadOnlyList<Account>> GetByCustomerPublicIdAsNoTrackingAsync(
        Guid customerPublicId,
        AccountStatus? status = null,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.Accounts
            .AsNoTracking()
            .Where(a => a.Customer.PublicId == customerPublicId);

        if (status.HasValue)
        {
            query = query.Where(a => a.Status == status.Value);
        }

        return await query
            .OrderBy(a => a.CreatedAtUtc)
            .ThenBy(a => a.Id)
            .ToListAsync(cancellationToken);
    }

    public Task<Account?> GetOwnedByPublicIdAsNoTrackingAsync(
        Guid customerPublicId,
        Guid accountPublicId,
        CancellationToken cancellationToken = default)
        => _dbContext.Accounts
            .AsNoTracking()
            .FirstOrDefaultAsync(
                a => a.PublicId == accountPublicId && a.Customer.PublicId == customerPublicId,
                cancellationToken);

    public async Task AddAsync(Account account, CancellationToken cancellationToken = default)
        => await _dbContext.Accounts.AddAsync(account, cancellationToken);
}

public sealed class DailyTransferLimitRepository : IDailyTransferLimitRepository
{
    private readonly BankingDbContext _dbContext;

    public DailyTransferLimitRepository(BankingDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<decimal> GetUsedAmountAsNoTrackingAsync(
        ulong accountId,
        DateOnly businessDateLocal,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.DailyTransferLimits
            .AsNoTracking()
            .Where(d => d.AccountId == accountId && d.TransferDateLocal == businessDateLocal)
            .Select(d => d.TotalTransferredAmount)
            .FirstOrDefaultAsync(cancellationToken);
    }
}

public sealed class RefreshTokenRepository : IRefreshTokenRepository
{
    private readonly BankingDbContext _dbContext;

    public RefreshTokenRepository(BankingDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<RefreshToken?> GetByHashWithCustomerAsync(string tokenHash, CancellationToken cancellationToken = default)
        => _dbContext.RefreshTokens
            .Include(r => r.Customer)
            .FirstOrDefaultAsync(r => r.TokenHash == tokenHash, cancellationToken);

    public async Task<IReadOnlyList<RefreshToken>> GetActiveByFamilyAsync(Guid tokenFamilyId, CancellationToken cancellationToken = default)
        => await _dbContext.RefreshTokens
            .Where(r => r.TokenFamilyId == tokenFamilyId && r.RevokedAtUtc == null)
            .ToListAsync(cancellationToken);

    public async Task AddAsync(RefreshToken refreshToken, CancellationToken cancellationToken = default)
        => await _dbContext.RefreshTokens.AddAsync(refreshToken, cancellationToken);
}

public sealed class AuditLogRepository : IAuditLogRepository
{
    private readonly BankingDbContext _dbContext;

    public AuditLogRepository(BankingDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(AuditLog auditLog, CancellationToken cancellationToken = default)
        => await _dbContext.AuditLogs.AddAsync(auditLog, cancellationToken);
}
