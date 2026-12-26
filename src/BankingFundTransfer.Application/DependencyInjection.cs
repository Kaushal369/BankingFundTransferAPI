using BankingFundTransfer.Application.Services;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace BankingFundTransfer.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddAutoMapper(typeof(DependencyInjection).Assembly);
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<ICustomerService, CustomerService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<ITransferService, TransferService>();
        services.AddScoped<IDepositService, DepositService>();
        services.AddScoped<ITransactionService, TransactionService>();

        return services;
    }
}
