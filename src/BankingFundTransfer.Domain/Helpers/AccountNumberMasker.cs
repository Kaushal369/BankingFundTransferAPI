namespace BankingFundTransfer.Domain.Helpers;

public static class AccountNumberMasker
{
    public static string Mask(string accountNumber)
    {
        if (string.IsNullOrWhiteSpace(accountNumber) || accountNumber.Length <= 4)
        {
            return "****";
        }

        return string.Concat("****", accountNumber.AsSpan(accountNumber.Length - 4));
    }
}
