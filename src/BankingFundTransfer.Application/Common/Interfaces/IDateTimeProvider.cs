namespace BankingFundTransfer.Application.Common.Interfaces;

public interface IDateTimeProvider
{
    DateTime UtcNow { get; }
    DateOnly TodayBusinessDate { get; }
    DateOnly ToBusinessDate(DateTime utcDateTime);
    DateTime GetNextBusinessDayResetUtc(DateTime utcDateTime);
}
