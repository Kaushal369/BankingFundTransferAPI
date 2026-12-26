using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using BankingFundTransfer.Application.DTOs.Transfers;

namespace BankingFundTransfer.Application.Services;

public static class TransferRequestHasher
{
    public static string ComputeCanonicalHash(InitiateTransferRequest request)
    {
        var destination = request.DestinationAccountNumber.Trim();
        var amount = request.Amount.ToString("F2", CultureInfo.InvariantCulture);
        var currency = request.Currency.Trim().ToUpperInvariant();
        var description = request.Description?.Trim() ?? string.Empty;

        var canonical = $"{destination}|{amount}|{currency}|{description}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
