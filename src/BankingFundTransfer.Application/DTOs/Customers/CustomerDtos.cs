namespace BankingFundTransfer.Application.DTOs.Customers;

public sealed record CustomerProfileResponse(
    Guid CustomerId,
    string FullName,
    string Email,
    string PhoneNumber,
    string Status,
    DateTime CreatedAtUtc);
