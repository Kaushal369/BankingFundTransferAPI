using BankingFundTransfer.Application.DTOs.Transactions;
using BankingFundTransfer.Domain.Enums;
using FluentValidation;

namespace BankingFundTransfer.Application.Validators.Transactions;

public sealed class TransactionHistoryQueryValidator : AbstractValidator<TransactionHistoryQuery>
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public TransactionHistoryQueryValidator()
    {
        RuleFor(x => x.PageNumber)
            .GreaterThanOrEqualTo(1)
            .WithMessage("PageNumber must be greater than or equal to 1.");

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, MaxPageSize)
            .WithMessage($"PageSize must be between 1 and {MaxPageSize}.");

        RuleFor(x => x)
            .Must(x => !x.StartDate.HasValue || !x.EndDate.HasValue || x.StartDate.Value <= x.EndDate.Value)
            .WithName("DateRange")
            .WithMessage("StartDate must be less than or equal to EndDate.");

        RuleFor(x => x.TransactionType)
            .Must(t => string.IsNullOrWhiteSpace(t) ||
                       Enum.TryParse<TransactionType>(t.Trim(), ignoreCase: true, out _))
            .WithMessage($"TransactionType must be one of: {string.Join(", ", Enum.GetNames<TransactionType>())}.");

        RuleFor(x => x.Status)
            .Must(s => string.IsNullOrWhiteSpace(s) ||
                       Enum.TryParse<TransactionStatus>(s.Trim(), ignoreCase: true, out _))
            .WithMessage($"Status must be one of: {string.Join(", ", Enum.GetNames<TransactionStatus>())}.");
    }
}
