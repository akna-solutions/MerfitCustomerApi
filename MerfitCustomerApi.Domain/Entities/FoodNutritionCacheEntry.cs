using MerfitCustomerApi.Domain.Common;
using MerfitCustomerApi.Domain.Entities.Enums;

namespace MerfitCustomerApi.Domain.Entities;

/// <summary>
/// Harici besin veri tabani (USDA, Open Food Facts) sorgu sonucu onbellegi (nutrition."FoodNutritionCache").
/// Ayni sorgu icin dis servise tekrar gidilmez. Bulunamayan sorgular da (Found = false) kisa sureligine tutulur.
/// Kayit tek bir kaynaga aittir; farkli kaynaklarin degerleri ayni kayitta bulunmaz.
/// </summary>
public class FoodNutritionCacheEntry : BaseEntity
{
    public FoodNutritionSource Source { get; set; }

    /// <summary>Normalize edilmis sorgu anahtari (ad + hal).</summary>
    public string QueryKey { get; set; } = string.Empty;

    public bool Found { get; set; }

    public string? ExternalId { get; set; }
    public string? Name { get; set; }

    /// <summary>Kaynaktaki veri turu (orn. "Foundation", "SR Legacy", "Survey (FNDDS)").</summary>
    public string? DataType { get; set; }

    public decimal? CaloriesPer100g { get; set; }
    public decimal? ProteinPer100g { get; set; }
    public decimal? CarbsPer100g { get; set; }
    public decimal? FatPer100g { get; set; }

    public DateTime ExpiresAt { get; set; }
}
