using BankingFundTransfer.Application.DTOs.Accounts;
using BankingFundTransfer.Domain.Enums;
using FluentValidation;

namespace BankingFundTransfer.Application.Validators.Accounts;

public sealed class AccountListQueryValidator : AbstractValidator<AccountListQuery>
{
    public AccountListQueryValidator()
    {
        RuleFor(x => x.Status)
            .Must(status => string.IsNullOrWhiteSpace(status) ||
                            Enum.TryParse<AccountStatus>(status.Trim(), ignoreCase: true, out _))
            .WithMessage($"Status must be one of: {string.Join(", ", Enum.GetNames<AccountStatus>())}.");
    }
}
