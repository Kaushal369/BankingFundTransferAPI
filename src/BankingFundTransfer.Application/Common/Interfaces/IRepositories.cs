using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;

namespace BankingFundTransfer.Application.Common.Interfaces;

public interface ICustomerRepository
{
    Task<Customer?> GetByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default);
    Task<Customer?> GetByPublicIdAsync(Guid publicId, CancellationToken cancellationToken = default);
    Task<Customer?> GetByPublicIdAsNoTrackingAsync(Guid publicId, CancellationToken cancellationToken = default);
    Task<bool> ExistsByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default);
    Task<bool> ExistsByPhoneNumberAsync(string phoneNumber, CancellationToken cancellationToken = default);
    Task AddAsync(Customer customer, CancellationToken cancellationToken = default);
}

public interface IAccountRepository
{
    Task<bool> ExistsByAccountNumberAsync(string accountNumber, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Account>> GetByCustomerPublicIdAsNoTrackingAsync(
        Guid customerPublicId,
        AccountStatus? status = null,
        CancellationToken cancellationToken = default);
    Task<Account?> GetOwnedByPublicIdAsNoTrackingAsync(
        Guid customerPublicId,
        Guid accountPublicId,
        CancellationToken cancellationToken = default);
    Task AddAsync(Account account, CancellationToken cancellationToken = default);
}

public interface IDailyTransferLimitRepository
{
    Task<decimal> GetUsedAmountAsNoTrackingAsync(
        ulong accountId,
        DateOnly businessDateLocal,
        CancellationToken cancellationToken = default);
}

public interface IRefreshTokenRepository
{
    Task<RefreshToken?> GetByHashWithCustomerAsync(string tokenHash, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RefreshToken>> GetActiveByFamilyAsync(Guid tokenFamilyId, CancellationToken cancellationToken = default);
    Task AddAsync(RefreshToken refreshToken, CancellationToken cancellationToken = default);
}

public interface IAuditLogRepository
{
    Task AddAsync(AuditLog auditLog, CancellationToken cancellationToken = default);
}

public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
    Task ExecuteInTransactionAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken = default);
}
