using AutoMapper;
using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.DTOs.Transactions;
using BankingFundTransfer.Domain.Helpers;

namespace BankingFundTransfer.Application.Mappings;

public sealed class TransactionMappingProfile : Profile
{
    public TransactionMappingProfile()
    {
        CreateMap<TransactionReadProjection, TransactionHistoryItemResponse>()
            .ForMember(dest => dest.TransactionId, opt => opt.MapFrom(src => src.TransactionPublicId))
            .ForMember(dest => dest.TransactionType, opt => opt.MapFrom(src => src.TransactionType.ToString()))
            .ForMember(dest => dest.Status, opt => opt.MapFrom(src => src.Status.ToString()))
            .ForMember(dest => dest.CounterpartyMaskedAccountNumber, opt => opt.MapFrom(src =>
                src.CounterpartyAccountNumber == null ? null : AccountNumberMasker.Mask(src.CounterpartyAccountNumber)))
            .ForMember(dest => dest.DepositChannel, opt => opt.MapFrom(src =>
                src.DepositChannel.HasValue ? src.DepositChannel.Value.ToString() : null));

        CreateMap<TransactionReadProjection, TransactionDetailsResponse>()
            .ForMember(dest => dest.TransactionId, opt => opt.MapFrom(src => src.TransactionPublicId))
            .ForMember(dest => dest.TransactionType, opt => opt.MapFrom(src => src.TransactionType.ToString()))
            .ForMember(dest => dest.Status, opt => opt.MapFrom(src => src.Status.ToString()))
            .ForMember(dest => dest.CounterpartyMaskedAccountNumber, opt => opt.MapFrom(src =>
                src.CounterpartyAccountNumber == null ? null : AccountNumberMasker.Mask(src.CounterpartyAccountNumber)))
            .ForMember(dest => dest.DepositChannel, opt => opt.MapFrom(src =>
                src.DepositChannel.HasValue ? src.DepositChannel.Value.ToString() : null));
    }
}
