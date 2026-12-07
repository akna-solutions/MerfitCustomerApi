using MerfitCustomerApi.Business.Common.Pagination;
using MerfitCustomerApi.Business.Dtos.Customer.FoodAnalysis;

namespace MerfitCustomerApi.Business.Interfaces.Services;

/// <summary>
/// Yemek fotografi analizi: analiz (AI yalnizca tanima + gramaj), besin degerlerinin veri kaynaklarindan bulunmasi,
/// kullanicinin duzenlemesi ve onayla gunluge kayit. Butun islemler analizin sahibi olan kullaniciyla sinirlidir.
/// </summary>
public interface IFoodAnalysisService
{
    Task<FoodAnalysisStatusDto> GetStatusAsync(long userId, CancellationToken cancellationToken = default);

    Task<FoodAnalysisResultDto> AnalyzeAsync(long userId, FoodImageUpload upload, CancellationToken cancellationToken = default);

    Task<FoodAnalysisResultDto> GetAsync(long userId, long analysisId, CancellationToken cancellationToken = default);

    Task<FoodAnalysisResultDto> UpdateItemsAsync(long userId, long analysisId, UpdateFoodAnalysisItemsRequest request, CancellationToken cancellationToken = default);

    Task<ConfirmFoodAnalysisResponse> ConfirmAsync(long userId, long analysisId, ConfirmFoodAnalysisRequest request, CancellationToken cancellationToken = default);

    Task<PagedResult<FoodAnalysisHistoryItemDto>> GetHistoryAsync(long userId, int page, int pageSize, CancellationToken cancellationToken = default);
}

public sealed record FoodImageUpload(ReadOnlyMemory<byte> Content, string? ContentType);
