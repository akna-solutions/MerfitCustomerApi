using System.ComponentModel.DataAnnotations;
using MerfitCustomerApi.Business.Dtos.Customer.Nutrition;

namespace MerfitCustomerApi.Business.Dtos.Customer.FoodAnalysis;

/// <summary>
/// Analiz sonucu (POST analyze, GET {id}, PUT {id}/items yaniti). Sabit sozlesme: alan adlari saglayicidan bagimsizdir.
/// Gramajlar fotograftan tahmindir (<see cref="IsEstimate"/>); besin degerleri model tarafindan uretilmez, tek bir
/// veri kaynagindan gelir (<see cref="FoodAnalysisItemDto.NutritionSource"/>). Sonuc otomatik kaydedilmez;
/// kullanici onaylayinca POST /api/food-analysis/{AnalysisId}/confirm cagrilir.
/// </summary>
public class FoodAnalysisResultDto
{
    /// <summary>Analiz kimligi (yalnizca analizi yapan kullanici kullanabilir).</summary>
    public long AnalysisId { get; set; }

    /// <summary>"analyzed" (onay bekliyor) | "confirmed" (gunluge eklendi).</summary>
    public string Status { get; set; } = "analyzed";

    /// <summary>Ogunun kisa adi (orn. "Mercimek çorbası ve pilav").</summary>
    public string FoodName { get; set; } = string.Empty;

    public List<FoodAnalysisItemDto> Items { get; set; } = new();

    /// <summary>Besin degeri bulunan kalemlerin kullanici gramajlarina gore toplami.</summary>
    public FoodAnalysisTotalsDto Totals { get; set; } = new();

    /// <summary>Genel tanima guveni (0-1). Kullaniciya dogruluk yuzdesi olarak gosterilmemelidir.</summary>
    public decimal Confidence { get; set; }

    /// <summary>"high" | "medium" | "low": kullaniciya gosterilecek nitel guven duzeyi.</summary>
    public string ConfidenceLevel { get; set; } = "medium";

    /// <summary>Degerler tahmini mi? Fotograf analizinde her zaman true.</summary>
    public bool IsEstimate { get; set; } = true;

    /// <summary>En az bir yemegin gramaji kullanici tarafindan kontrol edilmeli mi (dusuk guven / yuksek belirsizlik)?</summary>
    public bool NeedsPortionConfirmation { get; set; }

    /// <summary>En az bir kalemde besin degeri bulunamadi; kullanici katalogdan secmeli ya da kalemi silmeli.</summary>
    public bool NeedsFoodSelection { get; set; }

    /// <summary>good | blurry | dark | partial | unknown.</summary>
    public string ImageQuality { get; set; } = "unknown";

    /// <summary>Icerik belirsizse kullaniciya sorulacak kisa soru.</summary>
    public string? ClarificationQuestion { get; set; }

    /// <summary>Kullaniciya gosterilecek uyarilar (belirsiz porsiyon, gorunmeyen yag, eslesmeyen yiyecek vb.).</summary>
    public List<string> Warnings { get; set; } = new();

    /// <summary>Fotografta tanimlanamayan yiyeceklerin kisa tarifleri.</summary>
    public List<string> UnidentifiedItems { get; set; } = new();

    /// <summary>Son 24 saatte kalan analiz hakki.</summary>
    public int RemainingAnalyses { get; set; }

    /// <summary>true: ayni fotograf daha once analiz edilmisti; yeni AI cagrisi yapilmadi, kotadan dusmedi.</summary>
    public bool Reused { get; set; }

    /// <summary>Bu analizin ogune kaydedilebilecegi son an (UTC).</summary>
    public DateTime ConfirmBefore { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>GET /api/food-analysis/status yaniti: mobil analiz oncesi bilgilendirme ve kalan hak.</summary>
public class FoodAnalysisStatusDto
{
    /// <summary>Ozellik acik ve saglayici yapilandirilmis mi? false ise mobil "Fotoğrafla ekle"yi kapali gosterir.</summary>
    public bool Enabled { get; set; }

    /// <summary>Fotografin hangi saglayiciya gittigi ve nasil kullanilabilecegi (analiz oncesi gosterilir).</summary>
    public string DataNotice { get; set; } = string.Empty;

    /// <summary>Kullanici basina 24 saatlik analiz hakki.</summary>
    public int DailyLimit { get; set; }

    /// <summary>Son 24 saatte kalan analiz hakki.</summary>
    public int RemainingAnalyses { get; set; }
}

public class FoodAnalysisItemDto
{
    /// <summary>Analiz icindeki kalici sira numarasi (1'den baslar); duzenleme ve onayda yemegi tanimlar.</summary>
    public int ItemId { get; set; }

    /// <summary>Turkce ad.</summary>
    public string FoodName { get; set; } = string.Empty;

    /// <summary>Ingilizce ad (besin veri tabani aramasi icin).</summary>
    public string? EnglishName { get; set; }

    /// <summary>raw | boiled | grilled | fried | baked | roasted | steamed | sauteed | stewed | mixed | none | unknown.</summary>
    public string PreparationMethod { get; set; } = "unknown";

    /// <summary>raw | cooked | unknown. Gramaj ve besin degerleri bu hale aittir (cig/pismis karistirilmaz).</summary>
    public string CookingState { get; set; } = "unknown";

    /// <summary>Modelin tahmini gramaji (g).</summary>
    public decimal EstimatedGrams { get; set; }

    /// <summary>Gramaj tahmin araligi (g); fotograftan kesin olculemez.</summary>
    public decimal MinGrams { get; set; }

    public decimal MaxGrams { get; set; }

    /// <summary>Kullanicinin guncel gramaji (ilk analizde tahmini gramaj).</summary>
    public decimal Grams { get; set; }

    /// <summary><see cref="Grams"/> icin degerler; besin degeri yoksa null.</summary>
    public decimal? Calories { get; set; }

    public decimal? Protein { get; set; }

    public decimal? Carbs { get; set; }

    public decimal? Fat { get; set; }

    /// <summary>100 g icin degerler; mobil gramaj degisince toplami bunlarla anlik hesaplar. Eslesme yoksa null.</summary>
    public FoodAnalysisNutrientsDto? Per100g { get; set; }

    /// <summary>Tanima guveni (0-1). Kullaniciya yuzde olarak gosterilmemelidir.</summary>
    public decimal Confidence { get; set; }

    /// <summary>"high" | "medium" | "low".</summary>
    public string ConfidenceLevel { get; set; } = "medium";

    /// <summary>Porsiyon tahmininin belirsizligi: "low" | "medium" | "high".</summary>
    public string PortionUncertainty { get; set; } = "medium";

    /// <summary>Kullanicidan gramaji kontrol etmesi istenmeli mi?</summary>
    public bool NeedsPortionConfirmation { get; set; }

    /// <summary>Tahmini deger mi? Gramaj fotograftan tahmin edildigi icin her zaman true.</summary>
    public bool IsEstimate { get; set; } = true;

    /// <summary>Tahminin belirsiz oldugu durumlar (orn. "Kullanılan yağ miktarı görünmüyor").</summary>
    public string? Uncertainty { get; set; }

    public List<string> PossibleIngredients { get; set; } = new();

    /// <summary>Gorunmeyen yag/sos/tereyagi olabilir; gercek degerler daha yuksek olabilir.</summary>
    public bool MayContainHiddenFat { get; set; }

    /// <summary>"catalog" | "usda" | "open_food_facts" | "none".</summary>
    public string NutritionSource { get; set; } = FoodAnalysisNutritionSources.None;

    /// <summary>Kaynakta eslesen kaydin adi.</summary>
    public string? MatchedFoodName { get; set; }

    /// <summary>Katalog eslesmesinde ya da kullanici seciminde Food.Id.</summary>
    public long? MatchedFoodId { get; set; }

    /// <summary>Besin degeri bulunamadi: kullanici katalogdan secmeli ya da kalemi silmeli.</summary>
    public bool NeedsFoodSelection { get; set; }

    public bool IsUserAdded { get; set; }

    /// <summary>Eski istemciler icin: Uncertainty ile ayni.</summary>
    public string? Note { get; set; }
}

public class FoodAnalysisNutrientsDto
{
    public decimal Calories { get; set; }
    public decimal Protein { get; set; }
    public decimal Carbs { get; set; }
    public decimal Fat { get; set; }
}

public class FoodAnalysisTotalsDto
{
    public decimal Grams { get; set; }
    public decimal Calories { get; set; }
    public decimal Protein { get; set; }
    public decimal Carbs { get; set; }
    public decimal Fat { get; set; }
}

public static class FoodAnalysisNutritionSources
{
    public const string Catalog = "catalog";
    public const string Usda = "usda";
    public const string OpenFoodFacts = "open_food_facts";
    public const string None = "none";
}

/// <summary>
/// PUT /api/food-analysis/{analysisId}/items govdesi: kullanicinin duzenledigi kalem listesinin tamami. Listede
/// olmayan kalemler silinir; ItemId'siz kalemler yeni eklenir. Ad, pisirme yontemi ya da secilen besin degisen
/// kalemlerin besin degerleri sunucuda yeniden bulunur (AI cagrisi yapilmaz). Besin degerleri istemciden alinmaz.
/// </summary>
public class UpdateFoodAnalysisItemsRequest
{
    [Required(ErrorMessage = "Kalem listesi zorunludur.")]
    [MaxLength(15, ErrorMessage = "En fazla 15 yiyecek olabilir.")]
    public List<UpdateFoodAnalysisItem> Items { get; set; } = new();
}

public class UpdateFoodAnalysisItem
{
    /// <summary>Mevcut kalem; yeni eklenen kalemde bos.</summary>
    [Range(1, 1000, ErrorMessage = "Gecersiz yemek.")]
    public int? ItemId { get; set; }

    [Required(ErrorMessage = "Yiyecek adı zorunludur.")]
    [StringLength(80, MinimumLength = 2, ErrorMessage = "Yiyecek adı 2-80 karakter olmalıdır.")]
    public string Name { get; set; } = string.Empty;

    [StringLength(80, ErrorMessage = "İngilizce ad en fazla 80 karakter olabilir.")]
    public string? EnglishName { get; set; }

    /// <summary>raw | boiled | grilled | fried | baked | roasted | steamed | sauteed | stewed | mixed | none | unknown.</summary>
    [StringLength(20)]
    public string? PreparationMethod { get; set; }

    [Range(1, 3000, ErrorMessage = "Gramaj 1 ile 3000 arasında olmalıdır.")]
    public decimal Grams { get; set; }

    /// <summary>Kullanicinin besin aramasindan (GET /api/foods) sectigi besin; verilirse degerler bu besinden alinir.</summary>
    [Range(1, long.MaxValue, ErrorMessage = "Gecersiz besin.")]
    public long? FoodId { get; set; }
}

/// <summary>
/// POST /api/food-analysis/{analysisId}/confirm govdesi. Besin degerleri istemciden alinmaz; sunucudaki analiz
/// kaleminden okunur. Istemci yalnizca hangi yemeklerin hangi gramajla kaydedilecegini gonderir.
/// </summary>
public class ConfirmFoodAnalysisRequest
{
    /// <summary>"yyyy-MM-dd"; verilmezse bugun kabul edilir.</summary>
    public DateOnly? Date { get; set; }

    /// <summary>"Breakfast" | "Lunch" | "Dinner" | "Snack".</summary>
    [Required(ErrorMessage = "MealType alani zorunludur.")]
    public string MealType { get; set; } = string.Empty;

    [Required(ErrorMessage = "En az bir yemek secilmelidir.")]
    [MinLength(1, ErrorMessage = "En az bir yemek secilmelidir.")]
    [MaxLength(20, ErrorMessage = "En fazla 20 yemek kaydedilebilir.")]
    public List<ConfirmFoodAnalysisItem> Items { get; set; } = new();
}

public class ConfirmFoodAnalysisItem
{
    [Range(1, 1000, ErrorMessage = "Gecersiz yemek.")]
    public int ItemId { get; set; }

    /// <summary>Kullanicinin onayladigi gramaj (g).</summary>
    [Range(1, 3000, ErrorMessage = "Gramaj 1 ile 3000 arasinda olmalidir.")]
    public decimal Grams { get; set; }
}

/// <summary>Onay yaniti: gunluge eklenen kayitlar (mevcut CustomerMealEntryDto bicimi).</summary>
public class ConfirmFoodAnalysisResponse
{
    public long AnalysisId { get; set; }

    /// <summary>true: bu analiz daha once kaydedilmisti; yeni kayit olusturulmadi, ilk kaydin sonucu donuldu.</summary>
    public bool AlreadyLogged { get; set; }

    public List<CustomerMealEntryDto> Entries { get; set; } = new();
}

/// <summary>GET /api/food-analysis/history satiri.</summary>
public class FoodAnalysisHistoryItemDto
{
    public long AnalysisId { get; set; }

    /// <summary>"analyzed" | "confirmed".</summary>
    public string Status { get; set; } = "analyzed";

    public string FoodName { get; set; } = string.Empty;

    public int ItemCount { get; set; }

    /// <summary>Onaylananlarda kaydedilen, digerlerinde guncel gramajlara gore toplam kalori (eslesmeyenler haric).</summary>
    public decimal Calories { get; set; }

    public string? MealType { get; set; }

    /// <summary>"yyyy-MM-dd" (onaylananlarda).</summary>
    public string? Date { get; set; }

    /// <summary>Henuz onaylanmamis ve suresi dolmamis analiz devam ettirilebilir.</summary>
    public bool CanConfirm { get; set; }

    public DateTime CreatedAt { get; set; }
}
