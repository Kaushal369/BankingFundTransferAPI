using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Domain.Entities;
using Microsoft.AspNetCore.Identity;

namespace BankingFundTransfer.Infrastructure.Security;

public sealed class PasswordHasherService : IPasswordHasherService
{
    private readonly PasswordHasher<Customer> _hasher = new();

    public string HashPassword(Customer customer, string plainPassword)
    {
        return _hasher.HashPassword(customer, plainPassword);
    }

    public PasswordVerifyResult VerifyPassword(Customer customer, string hashedPassword, string providedPassword)
    {
        if (string.IsNullOrWhiteSpace(hashedPassword))
        {
            return PasswordVerifyResult.Failed;
        }

        var result = _hasher.VerifyHashedPassword(customer, hashedPassword, providedPassword);
        return result switch
        {
            PasswordVerificationResult.Success => PasswordVerifyResult.Success,
            PasswordVerificationResult.SuccessRehashNeeded => PasswordVerifyResult.SuccessRehashNeeded,
            _ => PasswordVerifyResult.Failed
        };
    }
}
