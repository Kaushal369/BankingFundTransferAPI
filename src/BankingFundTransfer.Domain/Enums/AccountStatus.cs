namespace BankingFundTransfer.Domain.Enums;

public enum AccountStatus
{
    PENDING_ACTIVATION,
    ACTIVE,
    DEBIT_FROZEN,
    FULL_FROZEN,
    CLOSED
}
