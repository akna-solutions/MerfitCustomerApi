namespace MerfitCustomerApi.Domain.Entities.Enums;

/// <summary>Yemek fotografi analizinin durumu (nutrition."FoodAnalysis"."Status").</summary>
public enum FoodPhotoAnalysisStatus
{
    /// <summary>Model yanit verdi, sonuc kullanicinin onayini bekliyor. Kalemler duzenlenebilir.</summary>
    Analyzed,

    /// <summary>Kullanici onayladi; secilen kalemler gunluge (Meal/MealItem) yazildi. Artik degismez.</summary>
    Confirmed,

    /// <summary>Saglayici hatasi, gecersiz yanit ya da guvenlik reddi. Maliyet takibi icin saklanir, onaylanamaz.</summary>
    Failed,
}

/// <summary>Bir kalemin 100 g besin degerlerinin geldigi tek kaynak. Farkli kaynaklarin degerleri asla birlestirilmez.</summary>
public enum FoodNutritionSource
{
    /// <summary>Eslesme yok: besin degeri uretilmez, kullanici katalogdan secmeli ya da kalemi silmeli.</summary>
    None,

    /// <summary>MBFit besin katalogu (nutrition."Food").</summary>
    Catalog,

    /// <summary>USDA FoodData Central (Foundation, SR Legacy, FNDDS).</summary>
    Usda,

    /// <summary>Open Food Facts metin aramasi.</summary>
    OpenFoodFacts,
}
