using MerfitCustomerApi.Domain.Common;
using MerfitCustomerApi.Domain.Entities.Enums;

namespace MerfitCustomerApi.Domain.Entities;

/// <summary>
/// Bir yemek fotografi analizi (nutrition."FoodAnalysis"). Fotografin kendisi saklanmaz; yalnizca SHA-256 ozeti
/// (ayni fotografin tekrar analizini engellemek icin), bicim/boyut bilgisi, model ve maliyet bilgisi tutulur.
/// Kalemler <see cref="FoodPhotoAnalysisItem"/>'dadir. Kota ve yonetim panelindeki AI listesi icin ayrica
/// ai."AiGenerationRequest" kaydi yazilir (<see cref="AiGenerationRequestId"/>).
/// </summary>
public class FoodPhotoAnalysis : BaseEntity
{
    /// <summary>Analizin sahibi (JWT'deki kullanici; istemciden alinmaz).</summary>
    public long UserId { get; set; }

    public long? AiGenerationRequestId { get; set; }

    /// <summary>Durum. Iyimser eszamanlilik belirtecidir: ayni analiz iki kez onaylanamaz.</summary>
    public FoodPhotoAnalysisStatus Status { get; set; }

    /// <summary>Yuklenen dosyanin SHA-256 ozeti (hex). Fotograf saklanmaz.</summary>
    public string ImageSha256 { get; set; } = string.Empty;

    public string ImageMimeType { get; set; } = string.Empty;
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }
    public int ImageBytes { get; set; }

    public string Provider { get; set; } = string.Empty;

    /// <summary>Yaniti ureten model (yedek modele gecildiyse o model).</summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>true: ucretli Gemini API kosullari (icerik urun gelistirmede kullanilmaz).</summary>
    public bool IsPaidTier { get; set; }

    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }

    /// <summary>Yapilandirmadaki fiyatlarla hesaplanan tahmini maliyet (USD). Fiyati bilinmeyen modelde null.</summary>
    public decimal? EstimatedCostUsd { get; set; }

    public int DurationMs { get; set; }

    public string? MealName { get; set; }

    /// <summary>Modelin genel tanima guveni (0-1). Kullaniciya yuzde olarak gosterilmez.</summary>
    public decimal? OverallConfidence { get; set; }

    /// <summary>good | blurry | dark | partial | unknown.</summary>
    public string? ImageQuality { get; set; }

    /// <summary>Icerik belirsizse kullaniciya sorulacak kisa soru (orn. "Çorba mercimek mi, ezogelin mi?").</summary>
    public string? ClarificationQuestion { get; set; }

    /// <summary>Tanimlanamayan yiyeceklerin kisa tarifleri.</summary>
    public List<string> UnidentifiedItems { get; set; } = new();

    /// <summary>Basarisiz analizde kisa hata kodu (orn. provider_error, invalid_response:no_valid_items).</summary>
    public string? FailureReason { get; set; }

    public DateTime? ConfirmedAt { get; set; }

    /// <summary>Breakfast | Lunch | Dinner | Snack.</summary>
    public string? ConfirmedMealType { get; set; }

    public DateOnly? ConfirmedDate { get; set; }
}
