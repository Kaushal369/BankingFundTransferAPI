using System.ComponentModel.DataAnnotations;

namespace BankingFundTransfer.Application.Common.Options;

public class DepositLimitOptions : IValidatableObject
{
    public const string SectionName = "DepositLimits";

    [Range(typeof(decimal), "0.01", "999999999999.99")]
    public decimal MinDepositAmount { get; set; } = 1.00m;

    [Range(typeof(decimal), "0.01", "999999999999.99")]
    public decimal MaxSingleDepositAmount { get; set; } = 1000000.00m;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MaxSingleDepositAmount < MinDepositAmount)
        {
            yield return new ValidationResult(
                "MaxSingleDepositAmount must be greater than or equal to MinDepositAmount.",
                new[] { nameof(MaxSingleDepositAmount) });
        }
    }
}
