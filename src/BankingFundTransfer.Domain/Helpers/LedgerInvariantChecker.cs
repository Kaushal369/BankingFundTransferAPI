using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using BankingFundTransfer.Domain.Exceptions;

namespace BankingFundTransfer.Domain.Helpers;

public static class LedgerInvariantChecker
{
    /// <summary>
    /// Enforces exact double-entry invariants for completed customer TRANSFER transactions.
    /// Does not apply to single-sided dev-seed OPENING_BALANCE entries.
    /// </summary>
    public static void EnsureBalancedTransfer(Transaction transaction, IReadOnlyCollection<TransactionEntry> entries)
    {
        if (transaction.TransactionType != TransactionType.TRANSFER)
        {
            throw new DomainException("LEDGER_INVALID_TYPE", "Double-entry transfer invariant applies only to TRANSFER transactions.");
        }

        if (transaction.Status != TransactionStatus.COMPLETED)
        {
            throw new DomainException("LEDGER_INVALID_STATUS", "Ledger entries are permitted only for COMPLETED transactions.");
        }

        if (!transaction.SourceAccountId.HasValue || transaction.SourceAccountId.Value == transaction.DestinationAccountId)
        {
            throw new DomainException("LEDGER_INVALID_ACCOUNTS", "TRANSFER must have distinct non-null source and destination accounts.");
        }

        if (entries.Count != 2)
        {
            throw new DomainException("LEDGER_ENTRY_COUNT_MISMATCH", $"Completed TRANSFER must have exactly 2 entries, found {entries.Count}.");
        }

        var debit = entries.SingleOrDefault(e => e.EntryType == EntryType.DEBIT);
        var credit = entries.SingleOrDefault(e => e.EntryType == EntryType.CREDIT);

        if (debit is null || credit is null)
        {
            throw new DomainException("LEDGER_ENTRY_PAIR_MISSING", "Completed TRANSFER must contain exactly one DEBIT and one CREDIT entry.");
        }

        if (debit.Amount != credit.Amount || debit.Amount != transaction.Amount || debit.Amount <= 0)
        {
            throw new DomainException("LEDGER_AMOUNT_MISMATCH", "DEBIT, CREDIT, and Transaction amounts must match and be positive.");
        }

        if (!string.Equals(debit.Currency, credit.Currency, StringComparison.Ordinal) ||
            !string.Equals(debit.Currency, transaction.Currency, StringComparison.Ordinal))
        {
            throw new DomainException("LEDGER_CURRENCY_MISMATCH", "DEBIT, CREDIT, and Transaction currencies must match.");
        }

        if (debit.AccountId != transaction.SourceAccountId.Value || credit.AccountId != transaction.DestinationAccountId)
        {
            throw new DomainException("LEDGER_ACCOUNT_MISMATCH", "Ledger entry accounts do not match transaction source/destination accounts.");
        }

        if (debit.BalanceAfter != debit.BalanceBefore - debit.Amount)
        {
            throw new DomainException("LEDGER_DEBIT_MATH_INVALID", "DEBIT BalanceAfter must equal BalanceBefore minus Amount.");
        }

        if (credit.BalanceAfter != credit.BalanceBefore + credit.Amount)
        {
            throw new DomainException("LEDGER_CREDIT_MATH_INVALID", "CREDIT BalanceAfter must equal BalanceBefore plus Amount.");
        }
    }

    /// <summary>
    /// Enforces single-sided CREDIT ledger invariants for completed Admin-initiated DEPOSIT transactions.
    /// A separate treasury/clearing GL counterpart account is outside the current project scope.
    /// </summary>
    public static void EnsureValidDeposit(Transaction transaction, IReadOnlyCollection<TransactionEntry> entries)
    {
        if (transaction.TransactionType != TransactionType.DEPOSIT)
        {
            throw new DomainException("LEDGER_INVALID_TYPE", "Single-sided deposit invariant applies only to DEPOSIT transactions.");
        }

        if (transaction.Status != TransactionStatus.COMPLETED)
        {
            throw new DomainException("LEDGER_INVALID_STATUS", "Ledger entries are permitted only for COMPLETED transactions.");
        }

        if (transaction.SourceAccountId.HasValue)
        {
            throw new DomainException("LEDGER_INVALID_ACCOUNTS", "DEPOSIT must have a null SourceAccountId.");
        }

        if (!transaction.DepositChannel.HasValue)
        {
            throw new DomainException("LEDGER_DEPOSIT_CHANNEL_MISSING", "DEPOSIT must specify a DepositChannel.");
        }

        if (string.IsNullOrWhiteSpace(transaction.ExternalReference))
        {
            throw new DomainException("LEDGER_EXTERNAL_REFERENCE_MISSING", "DEPOSIT must specify an ExternalReference.");
        }

        if (!transaction.InitiatedByCustomerId.HasValue)
        {
            throw new DomainException("LEDGER_INITIATOR_MISSING", "DEPOSIT must record the initiating admin CustomerId.");
        }

        if (entries.Count != 1)
        {
            throw new DomainException("LEDGER_ENTRY_COUNT_MISMATCH", $"Completed DEPOSIT must have exactly 1 entry, found {entries.Count}.");
        }

        var credit = entries.Single();
        if (credit.EntryType != EntryType.CREDIT)
        {
            throw new DomainException("LEDGER_ENTRY_TYPE_INVALID", "Completed DEPOSIT entry must be a CREDIT entry.");
        }

        if (credit.Amount != transaction.Amount || credit.Amount <= 0)
        {
            throw new DomainException("LEDGER_AMOUNT_MISMATCH", "CREDIT and Transaction amounts must match and be positive.");
        }

        if (!string.Equals(credit.Currency, transaction.Currency, StringComparison.Ordinal))
        {
            throw new DomainException("LEDGER_CURRENCY_MISMATCH", "CREDIT and Transaction currencies must match.");
        }

        if (credit.AccountId != transaction.DestinationAccountId)
        {
            throw new DomainException("LEDGER_ACCOUNT_MISMATCH", "CREDIT ledger entry account must match transaction destination account.");
        }

        if (credit.BalanceAfter != credit.BalanceBefore + credit.Amount)
        {
            throw new DomainException("LEDGER_CREDIT_MATH_INVALID", "CREDIT BalanceAfter must equal BalanceBefore plus Amount.");
        }
    }
}
