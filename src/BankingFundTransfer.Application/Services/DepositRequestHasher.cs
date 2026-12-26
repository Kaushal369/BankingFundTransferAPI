using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using BankingFundTransfer.Application.DTOs.Deposits;

namespace BankingFundTransfer.Application.Services;

public static class DepositRequestHasher
{
    public static string ComputeCanonicalHash(InitiateDepositRequest request)
    {
        var destination = request.DestinationAccountNumber.Trim();
        var amount = request.Amount.ToString("F2", CultureInfo.InvariantCulture);
        var currency = request.Currency.Trim().ToUpperInvariant();
        var channel = request.DepositChannel.Trim().ToUpperInvariant();
        var externalReference = request.ExternalReference.Trim().ToUpperInvariant();
        var description = request.Description?.Trim() ?? string.Empty;

        var canonical = $"DEPOSIT|{destination}|{amount}|{currency}|{channel}|{externalReference}|{description}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
