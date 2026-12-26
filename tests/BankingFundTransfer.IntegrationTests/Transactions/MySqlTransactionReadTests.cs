using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Domain.Enums;
using BankingFundTransfer.Infrastructure.Persistence;
using BankingFundTransfer.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BankingFundTransfer.IntegrationTests.Transactions;

/// <summary>
/// Verifies EF Core AsNoTracking SQL translation for transaction history and details
/// against the live MySQL 8.4 database (read-only; never modifies or drops data).
/// </summary>
public sealed class MySqlTransactionReadTests
{
    private sealed class RequiresMySqlFactAttribute : FactAttribute
    {
        public RequiresMySqlFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BANKING_TEST_MYSQL_CONNECTION")))
            {
                Skip = "Set BANKING_TEST_MYSQL_CONNECTION to run real MySQL 8.4 transaction read tests.";
            }
        }
    }

    private static BankingDbContext CreateDbContext()
    {
        var conn = Environment.GetEnvironmentVariable("BANKING_TEST_MYSQL_CONNECTION")!;
        var options = new DbContextOptionsBuilder<BankingDbContext>()
            .UseMySql(conn, new MySqlServerVersion(new Version(8, 4, 0)))
            .Options;
        return new BankingDbContext(options);
    }

    [RequiresMySqlFact]
    public async Task HistoryAndDetailsQueries_ShouldTranslateCleanlyOnMySql84_WithCorrectDirections()
    {
        await using var db = CreateDbContext();
        var repo = new TransactionReadRepository(db);

        // Read an existing completed transfer created during Phase 5 validation (read-only!).
        var sampleTx = await db.Transactions
            .AsNoTracking()
            .Where(t => t.TransactionType == TransactionType.TRANSFER && t.Status == TransactionStatus.COMPLETED)
            .Select(t => new
            {
                t.PublicId,
                SourceAccountId = t.SourceAccountId!.Value,
                t.DestinationAccountId,
                SourceCustomerPublicId = t.SourceAccount!.Customer.PublicId,
                DestCustomerPublicId = t.DestinationAccount.Customer.PublicId
            })
            .FirstOrDefaultAsync();

        sampleTx.Should().NotBeNull("expected at least one completed transfer in the local validation DB");

        // Sender history query (AsNoTracking + Skip/Take + descending sort)
        var (items, totalCount) = await repo.GetAccountTransactionsAsNoTrackingAsync(
            new TransactionHistoryFilter(
                sampleTx!.SourceAccountId,
                PageNumber: 1,
                PageSize: 10,
                StartDateUtc: null,
                EndDateUtc: null,
                TransactionType: TransactionType.TRANSFER,
                Status: TransactionStatus.COMPLETED));

        totalCount.Should().BeGreaterThan(0);
        items.Should().NotBeEmpty();
        items.Should().AllSatisfy(i =>
        {
            i.TransactionType.Should().Be(TransactionType.TRANSFER);
            i.Status.Should().Be(TransactionStatus.COMPLETED);
            i.BalanceBefore.Should().NotBeNull();
            i.BalanceAfter.Should().NotBeNull();
        });

        // Sender sees DEBIT; Receiver sees CREDIT; unrelated customer sees null
        var senderView = await repo.GetOwnedTransactionDetailsAsNoTrackingAsync(sampleTx.SourceCustomerPublicId, sampleTx.PublicId);
        senderView.Should().NotBeNull();
        senderView!.Direction.Should().Be("DEBIT");

        var receiverView = await repo.GetOwnedTransactionDetailsAsNoTrackingAsync(sampleTx.DestCustomerPublicId, sampleTx.PublicId);
        receiverView.Should().NotBeNull();
        receiverView!.Direction.Should().Be("CREDIT");

        var outsiderView = await repo.GetOwnedTransactionDetailsAsNoTrackingAsync(Guid.NewGuid(), sampleTx.PublicId);
        outsiderView.Should().BeNull();
    }
}
