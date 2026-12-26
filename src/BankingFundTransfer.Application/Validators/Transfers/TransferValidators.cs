using BankingFundTransfer.Application.Common.Options;
using BankingFundTransfer.Application.DTOs.Transfers;
using FluentValidation;
using Microsoft.Extensions.Options;

namespace BankingFundTransfer.Application.Validators.Transfers;

public sealed class InitiateTransferRequestValidator : AbstractValidator<InitiateTransferRequest>
{
    public InitiateTransferRequestValidator(IOptions<TransferLimitOptions> limitOptions)
    {
        var limits = limitOptions.Value;

        RuleFor(x => x.DestinationAccountNumber)
            .NotEmpty().WithMessage("Destination account number is required.")
            .MaximumLength(24)
            .Matches(@"^[0-9A-Za-z-]+$").WithMessage("Destination account number format is invalid.");

        RuleFor(x => x.Amount)
            .GreaterThan(0).WithMessage("Transfer amount must be greater than zero.")
            .Must(HasAtMostTwoDecimalPlaces).WithMessage("Transfer amount can have at most 2 decimal places.")
            .GreaterThanOrEqualTo(limits.MinTransferAmount)
                .WithMessage($"Transfer amount must be at least {limits.MinTransferAmount:F2}.")
            .LessThanOrEqualTo(limits.MaxSingleTransferAmount)
                .WithMessage($"Transfer amount must not exceed {limits.MaxSingleTransferAmount:F2}.");

        RuleFor(x => x.Currency)
            .NotEmpty().WithMessage("Currency is required.")
            .Matches(@"^[A-Za-z]{3}$").WithMessage("Currency must be a 3-letter ISO 4217 code.");

        RuleFor(x => x.Description)
            .MaximumLength(255)
            .When(x => x.Description is not null);
    }

    private static bool HasAtMostTwoDecimalPlaces(decimal amount)
        => decimal.Round(amount, 2) == amount;
}
