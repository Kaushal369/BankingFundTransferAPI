namespace BankingFundTransfer.Domain.Entities;

public class RefreshToken
{
    public ulong Id { get; set; }
    public ulong CustomerId { get; set; }
    public Guid TokenFamilyId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
    public string? ReplacedByTokenHash { get; set; }
    public string? CreatedByIp { get; set; }
    public string? UserAgent { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    public Customer Customer { get; set; } = null!;
}
