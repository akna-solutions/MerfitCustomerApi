using MerfitCustomerApi.Domain.Common;
using MerfitCustomerApi.Domain.Entities.Enums;

namespace MerfitCustomerApi.Domain.Entities;

/// <summary>
/// Analizdeki tek yiyecek (nutrition."FoodAnalysisItem"). Gramaj modelin tahminidir (servis edildigi, pismis hali);
/// 100 g besin degerleri tek bir kaynaktan (<see cref="Source"/>) gelir ve model tarafindan uretilmez.
/// Kaynak <see cref="FoodNutritionSource.None"/> ise degerler bostur; kalem bu haliyle onaylanamaz.
/// </summary>
public class FoodPhotoAnalysisItem : BaseEntity
{
    public long FoodAnalysisId { get; set; }

    /// <summary>Analiz icindeki kalici sira numarasi (1'den baslar); API'de itemId.</summary>
    public int Position { get; set; }

    /// <summary>Turkce ad (kullanici degistirebilir).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Ingilizce ad; USDA / Open Food Facts aramasinda kullanilir.</summary>
    public string? EnglishName { get; set; }

    /// <summary>Markasiz genel Turkce ad; katalog eslestirmesinde kullanilir.</summary>
    public string? GenericName { get; set; }

    /// <summary>raw | boiled | grilled | fried | baked | roasted | steamed | sauteed | stewed | mixed | none | unknown.</summary>
    public string PreparationMethod { get; set; } = "unknown";

    /// <summary>raw | cooked | unknown. Gramaj ve besin degerleri ayni hale aittir.</summary>
    public string CookingState { get; set; } = "unknown";

    public decimal EstimatedGrams { get; set; }
    public decimal MinGrams { get; set; }
    public decimal MaxGrams { get; set; }

    /// <summary>Kullanicinin son girdigi ya da onayladigi gramaj.</summary>
    public decimal Grams { get; set; }

    /// <summary>Tanima guveni (0-1).</summary>
    public decimal Confidence { get; set; }

    /// <summary>low | medium | high.</summary>
    public string PortionUncertainty { get; set; } = "medium";

    /// <summary>Tahminin belirsiz oldugu durumlar (orn. "Kullanılan yağ miktarı görünmüyor").</summary>
    public string? Uncertainty { get; set; }

    public List<string> PossibleIngredients { get; set; } = new();

    /// <summary>Gorunmeyen yag/sos/tereyagi olasiligi; degerler daha yuksek olabilir.</summary>
    public bool MayContainHiddenFat { get; set; }

    /// <summary>Modelin kaba enerji yogunlugu sinifi (very_low..very_high); yalnizca hatali eslesmeyi elemek icin.</summary>
    public string? EnergyDensity { get; set; }

    public FoodNutritionSource Source { get; set; }

    /// <summary>Katalog eslesmesinde ya da kullanicinin sectigi besinde nutrition."Food" kimligi.</summary>
    public long? SourceFoodId { get; set; }

    /// <summary>USDA fdcId ya da Open Food Facts urun kodu.</summary>
    public string? ExternalId { get; set; }

    /// <summary>Kaynaktaki eslesen kaydin adi.</summary>
    public string? MatchedName { get; set; }

    public decimal? CaloriesPer100g { get; set; }
    public decimal? ProteinPer100g { get; set; }
    public decimal? CarbsPer100g { get; set; }
    public decimal? FatPer100g { get; set; }

    /// <summary>Kullanici ekledi (modelden gelmedi).</summary>
    public bool IsUserAdded { get; set; }

    /// <summary>Kullanici adi, pisirme yontemini ya da besini degistirdi.</summary>
    public bool IsUserEdited { get; set; }

    /// <summary>Onaydan sonra olusan gunluk kaydi (nutrition."MealItem").</summary>
    public long? MealItemId { get; set; }
}
