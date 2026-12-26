using BankingFundTransfer.Domain.Enums;

namespace BankingFundTransfer.Domain.Entities;

public class Customer
{
    public ulong Id { get; set; }
    public Guid PublicId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public CustomerRole Role { get; set; } = CustomerRole.CUSTOMER;
    public CustomerStatus Status { get; set; } = CustomerStatus.ACTIVE;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public ICollection<Account> Accounts { get; set; } = new List<Account>();
    public ICollection<IdempotencyRequest> IdempotencyRequests { get; set; } = new List<IdempotencyRequest>();
    public ICollection<RefreshToken> RefreshTokens { get; set; } = new List<RefreshToken>();
    public ICollection<AuditLog> AuditLogs { get; set; } = new List<AuditLog>();
}
