using System.ComponentModel.DataAnnotations;

namespace BankingFundTransfer.Application.Common.Options;

public class TransferLimitOptions : IValidatableObject
{
    public const string SectionName = "TransferLimits";

    [Range(typeof(decimal), "0.01", "999999999999.99")]
    public decimal MinTransferAmount { get; set; } = 1.00m;

    [Range(typeof(decimal), "0.01", "999999999999.99")]
    public decimal MaxSingleTransferAmount { get; set; } = 100000.00m;

    [Range(typeof(decimal), "0.01", "999999999999.99")]
    public decimal DefaultDailyTransferLimitAmount { get; set; } = 200000.00m;

    [Required]
    public string BusinessTimeZoneId { get; set; } = "Asia/Kolkata";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MaxSingleTransferAmount < MinTransferAmount)
        {
            yield return new ValidationResult(
                "MaxSingleTransferAmount must be greater than or equal to MinTransferAmount.",
                new[] { nameof(MaxSingleTransferAmount) });
        }

        if (DefaultDailyTransferLimitAmount < MaxSingleTransferAmount)
        {
            yield return new ValidationResult(
                "DefaultDailyTransferLimitAmount must be greater than or equal to MaxSingleTransferAmount.",
                new[] { nameof(DefaultDailyTransferLimitAmount) });
        }
    }
}
