using AutoMapper;
using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.Common.Models;
using BankingFundTransfer.Application.DTOs.Customers;
using BankingFundTransfer.Domain.Enums;

namespace BankingFundTransfer.Application.Services;

public interface ICustomerService
{
    Task<Result<CustomerProfileResponse>> GetCurrentCustomerProfileAsync(CancellationToken cancellationToken = default);
}

public sealed class CustomerService : ICustomerService
{
    private readonly ICustomerRepository _customerRepository;
    private readonly ICurrentUser _currentUser;
    private readonly IMapper _mapper;

    public CustomerService(
        ICustomerRepository customerRepository,
        ICurrentUser currentUser,
        IMapper mapper)
    {
        _customerRepository = customerRepository;
        _currentUser = currentUser;
        _mapper = mapper;
    }

    public async Task<Result<CustomerProfileResponse>> GetCurrentCustomerProfileAsync(CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated || !_currentUser.CustomerPublicId.HasValue)
        {
            return Result<CustomerProfileResponse>.Failure(
                new AppError(401, "UNAUTHORIZED", "Authentication is required."));
        }

        var customer = await _customerRepository.GetByPublicIdAsNoTrackingAsync(
            _currentUser.CustomerPublicId.Value,
            cancellationToken);

        if (customer is null)
        {
            return Result<CustomerProfileResponse>.Failure(
                new AppError(404, "CUSTOMER_NOT_FOUND", "Customer profile was not found."));
        }

        if (customer.Status != CustomerStatus.ACTIVE)
        {
            return Result<CustomerProfileResponse>.Failure(
                new AppError(403, "CUSTOMER_INACTIVE", "Customer account is not active."));
        }

        return Result<CustomerProfileResponse>.Success(_mapper.Map<CustomerProfileResponse>(customer));
    }
}
