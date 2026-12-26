using AutoMapper;
using BankingFundTransfer.Application.DTOs.Accounts;
using BankingFundTransfer.Application.DTOs.Customers;
using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Helpers;

namespace BankingFundTransfer.Application.Mappings;

public sealed class CustomerAccountMappingProfile : Profile
{
    public CustomerAccountMappingProfile()
    {
        CreateMap<Customer, CustomerProfileResponse>()
            .ForCtorParam("CustomerId", opt => opt.MapFrom(src => src.PublicId))
            .ForCtorParam("FullName", opt => opt.MapFrom(src => src.FullName))
            .ForCtorParam("Email", opt => opt.MapFrom(src => src.Email))
            .ForCtorParam("PhoneNumber", opt => opt.MapFrom(src => src.PhoneNumber))
            .ForCtorParam("Status", opt => opt.MapFrom(src => src.Status.ToString()))
            .ForCtorParam("CreatedAtUtc", opt => opt.MapFrom(src => src.CreatedAtUtc));

        CreateMap<Account, AccountSummaryResponse>()
            .ForMember(dest => dest.AccountId, opt => opt.MapFrom(src => src.PublicId))
            .ForMember(dest => dest.MaskedAccountNumber, opt => opt.MapFrom(src => AccountNumberMasker.Mask(src.AccountNumber)))
            .ForMember(dest => dest.AccountType, opt => opt.MapFrom(src => src.AccountType.ToString()))
            .ForMember(dest => dest.Status, opt => opt.MapFrom(src => src.Status.ToString()));

        CreateMap<Account, AccountDetailsResponse>()
            .ForMember(dest => dest.AccountId, opt => opt.MapFrom(src => src.PublicId))
            .ForMember(dest => dest.AccountType, opt => opt.MapFrom(src => src.AccountType.ToString()))
            .ForMember(dest => dest.Status, opt => opt.MapFrom(src => src.Status.ToString()))
            .ForMember(dest => dest.DailyUsedAmount, opt => opt.Ignore())
            .ForMember(dest => dest.DailyRemainingAmount, opt => opt.Ignore())
            .ForMember(dest => dest.BusinessDateIst, opt => opt.Ignore())
            .ForMember(dest => dest.LimitResetsAtUtc, opt => opt.Ignore());

        CreateMap<Account, AccountBalanceResponse>()
            .ForMember(dest => dest.AccountId, opt => opt.MapFrom(src => src.PublicId))
            .ForMember(dest => dest.Status, opt => opt.MapFrom(src => src.Status.ToString()))
            .ForMember(dest => dest.DailyUsedAmount, opt => opt.Ignore())
            .ForMember(dest => dest.DailyRemainingAmount, opt => opt.Ignore())
            .ForMember(dest => dest.BusinessDateIst, opt => opt.Ignore())
            .ForMember(dest => dest.LimitResetsAtUtc, opt => opt.Ignore())
            .ForMember(dest => dest.AsOfUtc, opt => opt.Ignore());
    }
}
