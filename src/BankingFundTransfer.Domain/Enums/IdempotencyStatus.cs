namespace BankingFundTransfer.Domain.Enums;

public enum IdempotencyStatus
{
    PROCESSING,
    COMPLETED,
    FAILED
}
