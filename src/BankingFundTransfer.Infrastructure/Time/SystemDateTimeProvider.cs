using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.Common.Options;
using Microsoft.Extensions.Options;

namespace BankingFundTransfer.Infrastructure.Time;

public class SystemDateTimeProvider : IDateTimeProvider
{
    private readonly TimeZoneInfo _businessTimeZone;

    public SystemDateTimeProvider(IOptions<TransferLimitOptions> options)
    {
        _businessTimeZone = TimeZoneInfo.FindSystemTimeZoneById(options.Value.BusinessTimeZoneId);
    }

    public DateTime UtcNow => DateTime.UtcNow;

    public DateOnly TodayBusinessDate => ToBusinessDate(UtcNow);

    public DateOnly ToBusinessDate(DateTime utcDateTime)
    {
        var utc = DateTime.SpecifyKind(utcDateTime, DateTimeKind.Utc);
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, _businessTimeZone);
        return DateOnly.FromDateTime(local);
    }

    public DateTime GetNextBusinessDayResetUtc(DateTime utcDateTime)
    {
        var nextLocalDate = ToBusinessDate(utcDateTime).AddDays(1);
        var nextLocalMidnight = nextLocalDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(nextLocalMidnight, _businessTimeZone);
    }
}
