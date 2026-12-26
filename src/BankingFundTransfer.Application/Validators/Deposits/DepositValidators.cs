using BankingFundTransfer.Application.Common.Options;
using BankingFundTransfer.Application.DTOs.Deposits;
using BankingFundTransfer.Domain.Enums;
using FluentValidation;
using Microsoft.Extensions.Options;

namespace BankingFundTransfer.Application.Validators.Deposits;

public sealed class InitiateDepositRequestValidator : AbstractValidator<InitiateDepositRequest>
{
    public const int MaxExternalReferenceLength = 100;

    public InitiateDepositRequestValidator(IOptions<DepositLimitOptions> limitOptions)
    {
        var limits = limitOptions.Value;

        RuleFor(x => x.DestinationAccountNumber)
            .NotEmpty().WithMessage("Destination account number is required.")
            .MaximumLength(24)
            .Matches(@"^[0-9A-Za-z-]+$").WithMessage("Destination account number format is invalid.");

        RuleFor(x => x.Amount)
            .GreaterThan(0).WithMessage("Deposit amount must be greater than zero.")
            .Must(HasAtMostTwoDecimalPlaces).WithMessage("Deposit amount can have at most 2 decimal places.")
            .GreaterThanOrEqualTo(limits.MinDepositAmount)
                .WithMessage($"Deposit amount must be at least {limits.MinDepositAmount:F2}.")
            .LessThanOrEqualTo(limits.MaxSingleDepositAmount)
                .WithMessage($"Deposit amount must not exceed {limits.MaxSingleDepositAmount:F2}.");

        RuleFor(x => x.Currency)
            .NotEmpty().WithMessage("Currency is required.")
            .Matches(@"^[A-Za-z]{3}$").WithMessage("Currency must be a 3-letter ISO 4217 code.");

        RuleFor(x => x.DepositChannel)
            .NotEmpty().WithMessage("Deposit channel is required.")
            .Must(c => !string.IsNullOrWhiteSpace(c) &&
                       Enum.TryParse<DepositChannel>(c.Trim(), ignoreCase: true, out _))
            .WithMessage($"DepositChannel must be one of: {string.Join(", ", Enum.GetNames<DepositChannel>())}.");

        RuleFor(x => x.ExternalReference)
            .NotEmpty().WithMessage("External reference is required.")
            .Must(r => !string.IsNullOrWhiteSpace(r) && r.Trim().Length <= MaxExternalReferenceLength)
            .WithMessage($"External reference must be between 1 and {MaxExternalReferenceLength} characters.")
            .Matches(@"^[0-9A-Za-z._:/-]+$").WithMessage("External reference contains invalid characters.");

        RuleFor(x => x.Description)
            .MaximumLength(255)
            .When(x => x.Description is not null);
    }

    private static bool HasAtMostTwoDecimalPlaces(decimal amount)
        => decimal.Round(amount, 2) == amount;
}
