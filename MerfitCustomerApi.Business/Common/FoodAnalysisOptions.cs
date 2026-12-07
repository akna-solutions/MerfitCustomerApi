namespace MerfitCustomerApi.Business.Common;

/// <summary>
/// appsettings.json icindeki "FoodAnalysis" bolumu: yemek fotografindan kalori analizi (POST /api/food-analysis/analyze).
///
/// Ilk saglayici Gemini'dir; saglayici <see cref="Interfaces.Services.IFoodImageAnalysisProvider"/> arayuzunun
/// arkasindadir. API anahtari buraya YAZILMAZ: FoodAnalysis__Gemini__ApiKey ya da (beslenme asistaniyla ortak)
/// GEMINI_API_KEY ortam degiskeni ile verilir. Anahtar yoksa analiz ucu 503 doner, uygulamanin geri kalani etkilenmez.
/// </summary>
public class FoodAnalysisOptions
{
    public const string SectionName = "FoodAnalysis";

    /// <summary>false ise analiz ucu 503 doner.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Aktif saglayici. Su an yalnizca Gemini.</summary>
    public string Provider { get; set; } = NutritionAiProviderNames.Gemini;

    public NutritionAiProviderSettings Gemini { get; set; } = new()
    {
        BaseUrl = "https://generativelanguage.googleapis.com/v1beta/",
        // Gemini 2.5 Flash-Lite: en dusuk maliyetli goruntu destekli model; dusunme varsayilan olarak kapali.
        Model = "gemini-2.5-flash-lite",
        // Ticari kullanim ucretli API kosullarina gore yapilir (icerik Google urunlerini gelistirmede kullanilmaz).
        // Anahtarin projesinde faturalandirma acik degilse FoodAnalysis__Gemini__Paid=false yapilmalidir; o zaman
        // mobilde ucretsiz katman bilgilendirmesi gosterilir.
        Paid = true,
    };

    /// <summary>
    /// Ana model 503 (yogun) ya da 429 (kota) donerse sirayla denenen yedek Gemini modelleri. Her modelin kapasitesi ve
    /// ucretsiz kotasi ayridir. Virgulle ayrilir (ortam degiskeniyle tek satirda degissin diye dizi degil); bos deger
    /// yedegi kapatir.
    /// </summary>
    public string? FallbackModels { get; set; } = "gemini-flash-lite-latest";

    /// <summary>Kabul edilen en buyuk fotograf (bayt). Mobil uygulama yuklemeden once ~1280 px JPEG'e kucultur (genelde 150-500 KB).</summary>
    public int MaxImageBytes { get; set; } = 4 * 1024 * 1024;

    /// <summary>Kenar basina en kucuk / en buyuk piksel. Cok kucuk goruntuden anlamli tahmin cikmaz.</summary>
    public int MinImageDimension { get; set; } = 200;

    public int MaxImageDimension { get; set; } = 8000;

    /// <summary>
    /// Tek saglayici cagrisinin zaman asimi (saniye). Mobil istemci 95 sn bekler; sira bekleme (QueueTimeoutSeconds)
    /// ile birlikte bunun altinda kalmalidir.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 60;

    /// <summary>Gecici hatalarda (5xx, baglanti) en fazla ek deneme.</summary>
    public int MaxRetries { get; set; } = 1;

    /// <summary>Yanit basina en fazla cikti token'i (modelin dusunme token'lari dahil).</summary>
    public int MaxOutputTokens { get; set; } = 2048;

    /// <summary>
    /// Gemini 3.x modellerinin dusunme duzeyi (generationConfig.thinkingConfig.thinkingLevel: minimal, low, medium, high).
    /// Varsayilan dusunme gorselli istekte yaniti 40 sn'yi asacak kadar uzatabiliyor; tablo okumak icin "low" yeterli.
    /// Bos birakilirsa alan gonderilmez (thinkingLevel desteklemeyen Gemini 2.5 modelleri icin).
    /// </summary>
    public string? ThinkingLevel { get; set; } = "low";

    /// <summary>
    /// Model basina ucretli katman fiyatlari (USD / 1M token). Maliyet tahmini ve kullanici basina maliyet raporu icin
    /// kullanilir; anahtar model adinin basidir (en uzun eslesen kullanilir). Fiyati olmayan modelde maliyet null kalir,
    /// token sayilari yine saklanir. Ucretsiz katmanda (Gemini.Paid=false) maliyet 0 yazilir.
    /// Kaynak: https://ai.google.dev/gemini-api/docs/pricing (Standard, metin/gorsel girdi).
    /// </summary>
    public Dictionary<string, FoodAnalysisModelPrice> Pricing { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gemini-2.5-flash-lite"] = new() { InputPerMillionUsd = 0.10m, OutputPerMillionUsd = 0.40m },
        ["gemini-2.5-flash"] = new() { InputPerMillionUsd = 0.30m, OutputPerMillionUsd = 2.50m },
    };

    /// <summary>Besin degeri kaynaklari (MBFit katalogu her zaman ilk siradadir).</summary>
    public FoodNutritionSourcesOptions NutritionSources { get; set; } = new();

    /// <summary>Dusuk tutulur: ayni fotografta tutarli sonuc beklenir.</summary>
    public double Temperature { get; set; } = 0.2;

    /// <summary>Bu sunucu orneginden ayni anda en fazla analiz (ucretsiz kotanin dakikalik sinirlarini korur).</summary>
    public int MaxConcurrentRequests { get; set; } = 3;

    /// <summary>Eszamanlilik sirasinda en fazla bekleme (saniye); asilirsa "yogun" yaniti doner.</summary>
    public int QueueTimeoutSeconds { get; set; } = 10;

    /// <summary>Saglayici 429 dondurup Retry-After vermediyse analizlerin durdurulacagi sure (saniye).</summary>
    public int DefaultCooldownSeconds { get; set; } = 30;

    /// <summary>Kullanici basina dakikada en fazla kalem duzenleme istegi (PUT .../items; harici besin aramasi yapabilir).</summary>
    public int PerUserEditsPerMinute { get; set; } = 20;

    /// <summary>Kullanici basina dakikada en fazla analiz istegi (HTTP hiz siniri).</summary>
    public int PerUserRequestsPerMinute { get; set; } = 4;

    /// <summary>IP basina dakikada en fazla analiz istegi (vekil sunucu arkasinda tum istekler tek IP gorunebilir).</summary>
    public int PerIpRequestsPerMinute { get; set; } = 30;

    /// <summary>Kullanici basina son 24 saatte en fazla basarili analiz. Basarisiz analizler sayilmaz.</summary>
    public int DailyAnalysisLimitPerUser { get; set; } = 15;

    /// <summary>Tek fotograftan dondurulen en fazla yemek.</summary>
    public int MaxItems { get; set; } = 8;

    /// <summary>Analiz sonucu bu sure icinde ogune kaydedilebilir (saat).</summary>
    public int ConfirmWindowHours { get; set; } = 24;

    /// <summary>Analiz sonucunun (yemek adlari, degerler) saklanma suresi (gun). Fotograf hic saklanmaz.</summary>
    public int ResultRetentionDays { get; set; } = 30;

    /// <summary>"Bugun" ve kayit tarihinin gecerli araligini belirlemek icin kullanicinin varsayilan saat dilimi.</summary>
    public string TimeZone { get; set; } = "Europe/Istanbul";

    /// <summary>Gecmise donuk kaydedilebilecek en fazla gun.</summary>
    public int MaxPastDays { get; set; } = 30;

    /// <summary>
    /// Mobilde analiz oncesi gosterilen bilgilendirme. Bos birakilirsa Gemini.Paid degerine gore
    /// <see cref="PaidDataNotice"/> ya da <see cref="FreeDataNotice"/> kullanilir.
    /// </summary>
    public string? DataNotice { get; set; }

    public const string PaidDataNotice =
        "Fotoğrafın yalnızca analiz için Google Gemini'ye gönderilir ve sunucularımızda saklanmaz. Fotoğrafta yüzün, " +
        "belgen ya da kişisel bilgin görünmesin. Değerler tahminidir, tıbbi beslenme tavsiyesi yerine geçmez.";

    public const string FreeDataNotice =
        "Fotoğrafın analiz için Google Gemini'ye gönderilir ve sunucularımızda saklanmaz. Ücretsiz kullanımda Google, " +
        "gönderilen içeriği hizmetlerini geliştirmek için kullanabilir ve inceleyebilir; fotoğrafta yüzün, belgen ya da " +
        "kişisel bilgin görünmesin. Değerler tahminidir, tıbbi beslenme tavsiyesi yerine geçmez.";

    public string ResolveDataNotice() =>
        !string.IsNullOrWhiteSpace(DataNotice) ? DataNotice! : Gemini.Paid ? PaidDataNotice : FreeDataNotice;

    /// <summary>Verilen model ve token sayilari icin tahmini maliyet (USD); fiyat bilinmiyorsa null.</summary>
    public decimal? EstimateCostUsd(string? model, int inputTokens, int outputTokens)
    {
        if (!Gemini.Paid) return 0m;
        if (string.IsNullOrWhiteSpace(model)) return null;
        var name = model.Trim();
        if (name.StartsWith("models/", StringComparison.OrdinalIgnoreCase)) name = name["models/".Length..];
        var price = Pricing
            .Where(p => name.StartsWith(p.Key, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p.Key.Length)
            .Select(p => p.Value)
            .FirstOrDefault();
        if (price is null) return null;
        return Math.Round((inputTokens * price.InputPerMillionUsd + outputTokens * price.OutputPerMillionUsd) / 1_000_000m, 6);
    }
}

/// <summary>Bir modelin ucretli katman fiyati (USD / 1M token).</summary>
public class FoodAnalysisModelPrice
{
    public decimal InputPerMillionUsd { get; set; }
    public decimal OutputPerMillionUsd { get; set; }
}

/// <summary>
/// Fotograf analizinde besin degeri kaynaklari. Oncelik: MBFit katalogu -> USDA FoodData Central -> Open Food Facts.
/// Sonuclar nutrition."FoodNutritionCache" tablosunda ve bellekte onbelleklenir.
/// </summary>
public class FoodNutritionSourcesOptions
{
    public UsdaFoodDataCentralOptions Usda { get; set; } = new();

    public OpenFoodFactsSearchOptions OpenFoodFacts { get; set; } = new();

    /// <summary>Bulunan sonucun onbellekte kalma suresi (gun).</summary>
    public int CacheDays { get; set; } = 30;

    /// <summary>Bulunamayan sorgunun onbellekte kalma suresi (saat); bu surede dis servise tekrar gidilmez.</summary>
    public int NegativeCacheHours { get; set; } = 24;

    /// <summary>Tek analizde ayni anda en fazla dis besin sorgusu.</summary>
    public int MaxParallelLookups { get; set; } = 4;

    /// <summary>
    /// Bir istekteki tum dis besin sorgulari icin toplam sure (saniye). Asilirsa eslesmeyen kalemler "eslesme yok"
    /// olarak doner (onbelleklenmez) ve kullanici katalogdan secer.
    /// </summary>
    public int LookupBudgetSeconds { get; set; } = 12;
}

/// <summary>
/// USDA FoodData Central (https://fdc.nal.usda.gov, CC0 kamu malı). Anahtar appsettings'e yazilmaz:
/// FoodAnalysis__NutritionSources__Usda__ApiKey ya da USDA_FDC_API_KEY ortam degiskeni (api.data.gov'dan ucretsiz,
/// saatte 1000 istek). Anahtar yoksa kaynak atlanir; DEMO_KEY uretimde kullanilmamalidir (saatte 30 istek).
/// </summary>
public class UsdaFoodDataCentralOptions
{
    public const string ApiKeyEnvironmentVariable = "USDA_FDC_API_KEY";

    public bool Enabled { get; set; } = true;
    public string BaseUrl { get; set; } = "https://api.nal.usda.gov/fdc/v1/";
    public string? ApiKey { get; set; }

    /// <summary>Markasiz genel besin veri turleri; Branded bilerek disarida.</summary>
    public string DataTypes { get; set; } = "Foundation,SR Legacy,Survey (FNDDS)";

    public int TimeoutSeconds { get; set; } = 6;
    public int PageSize { get; set; } = 15;

    public string? ResolveApiKey()
    {
        var key = string.IsNullOrWhiteSpace(ApiKey) ? Environment.GetEnvironmentVariable(ApiKeyEnvironmentVariable) : ApiKey;
        return string.IsNullOrWhiteSpace(key) ? null : key.Trim();
    }
}

/// <summary>Open Food Facts metin aramasi (BaseUrl/User-Agent ust duzey "OpenFoodFacts" bolumunden gelir).</summary>
public class OpenFoodFactsSearchOptions
{
    public bool Enabled { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 6;
    public int PageSize { get; set; } = 10;
}
