using System.ComponentModel.DataAnnotations;

namespace BankingFundTransfer.Application.Common.Options;

public class CurrencyOptions
{
    public const string SectionName = "CurrencyOptions";

    [Required]
    [RegularExpression("^[A-Z]{3}$", ErrorMessage = "DefaultCurrency must be a 3-letter uppercase ISO 4217 code.")]
    public string DefaultCurrency { get; set; } = "INR";
}
