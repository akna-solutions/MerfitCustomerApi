using MerfitCustomerApi.Domain.Entities.Enums;

namespace MerfitCustomerApi.Business.Services.FoodAnalysis.Nutrition;

/// <summary>Bir yiyecek icin besin degeri aramasi. Degerler her zaman 100 g ve <see cref="CookingState"/> halindedir.</summary>
/// <param name="Name">Turkce ad (kullanicinin gordugu).</param>
/// <param name="GenericName">Markasiz Turkce genel ad (katalog eslestirmesi).</param>
/// <param name="EnglishName">Ingilizce ad (USDA / Open Food Facts); yoksa harici kaynaklarda yalnizca Turkce ad aranir.</param>
/// <param name="PreparationMethod">raw | boiled | grilled | fried | ... | unknown.</param>
/// <param name="CookingState">raw | cooked | unknown.</param>
/// <param name="EnergyDensity">Modelin kaba enerji yogunlugu sinifi; yalnizca hatali eslesmeyi elemek icin, null olabilir.</param>
public sealed record NutritionQuery(
    string Name,
    string? GenericName,
    string? EnglishName,
    string PreparationMethod,
    string CookingState,
    string? EnergyDensity);

/// <summary>
/// Tek kaynaktan gelen 100 g besin degerleri. Kalori ve makrolar her zaman ayni kaynagin ayni kaydindandir;
/// farkli kaynaklarin degerleri birlestirilmez.
/// </summary>
public sealed record NutritionMatch(
    FoodNutritionSource Source,
    string MatchedName,
    long? FoodId,
    string? ExternalId,
    string? DataType,
    decimal CaloriesPer100g,
    decimal ProteinPer100g,
    decimal CarbsPer100g,
    decimal FatPer100g);

/// <summary>Harici kaynagin aday kaydi (dogrulanmamis, 100 g degerleri).</summary>
public sealed record ExternalFoodCandidate(
    string ExternalId,
    string Name,
    string? DataType,
    decimal? CaloriesPer100g,
    decimal? ProteinPer100g,
    decimal? CarbsPer100g,
    decimal? FatPer100g);

/// <summary>Harici besin veri tabani (USDA FoodData Central, Open Food Facts).</summary>
public interface IExternalNutritionSource
{
    FoodNutritionSource Source { get; }

    /// <summary>Kaynak acik ve (gerekiyorsa) anahtari ayarli mi?</summary>
    bool IsEnabled { get; }

    /// <summary>Sorgu icin kaynaga gidilecek arama metinleri; bos ise kaynak bu sorgu icin atlanir.</summary>
    IReadOnlyList<string> SearchTerms(NutritionQuery query);

    /// <summary>Kaynakta arama yapar. Ulasilamazsa <see cref="ExternalNutritionSourceException"/> firlatir (sonuc onbelleklenmez).</summary>
    Task<IReadOnlyList<ExternalFoodCandidate>> SearchAsync(string term, CancellationToken cancellationToken);
}

/// <summary>Harici kaynak gecici olarak kullanilamiyor (zaman asimi, 5xx, 429). "Bulunamadi"dan farklidir.</summary>
public sealed class ExternalNutritionSourceException : Exception
{
    public ExternalNutritionSourceException(string source, string reason, Exception? inner = null)
        : base($"{source} besin kaynagi kullanilamadi: {reason}", inner)
    {
        Reason = reason;
    }

    public string Reason { get; }
}

/// <summary>100 g degerlerinin fiziksel olarak mumkun ve kendi icinde tutarli olup olmadigini kontrol eder.</summary>
public static class NutritionValueGuard
{
    public static bool IsPlausible(decimal kcal, decimal protein, decimal carbs, decimal fat)
    {
        if (kcal < 0 || kcal > 900) return false;
        if (protein < 0 || protein > 100 || carbs < 0 || carbs > 100 || fat < 0 || fat > 100) return false;
        if (protein + carbs + fat > 105) return false;
        // Atwater (4/4/9). Lif, seker alkolleri ve alkol kucuk sapma yaratir; buyuk sapma hatali veridir.
        var atwater = 4 * protein + 4 * carbs + 9 * fat;
        return Math.Abs(kcal - atwater) <= Math.Max(40m, kcal * 0.35m);
    }

    /// <summary>Enerji yogunlugu sinifi icin kabul edilen kcal/100 g araligi (komsu siniflar dahil, genis tutulur).</summary>
    public static bool IsEnergyCompatible(string? energyDensity, decimal kcal)
    {
        var index = energyDensity is null ? -1 : Array.IndexOf(FoodAnalysisPrompt.EnergyDensities, energyDensity);
        if (index < 0) return true;
        decimal[] low = { 0, 40, 100, 200, 380 };
        decimal[] high = { 60, 150, 260, 480, 900 };
        var lo = low[Math.Max(0, index - 1)];
        var hi = high[Math.Min(high.Length - 1, index + 1)];
        return kcal >= lo && kcal <= hi;
    }
}
