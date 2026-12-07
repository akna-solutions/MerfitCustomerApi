using MerfitCustomerApi.Business.Common;
using MerfitCustomerApi.Business.Dtos.Customer.FoodAnalysis;
using MerfitCustomerApi.Business.Interfaces.Services;
using MerfitCustomerApi.Business.Services.FoodAnalysis;
using MerfitCustomerApi.Business.Services.FoodAnalysis.Nutrition;
using MerfitCustomerApi.Business.Services.Foods;
using MerfitCustomerApi.Business.Tests.TestHelpers;
using MerfitCustomerApi.Domain.Entities;
using MerfitCustomerApi.Domain.Entities.Enums;
using MerfitCustomerApi.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;
using static MerfitCustomerApi.Business.Tests.FoodAnalysis.FoodAnalysisTestData;

namespace MerfitCustomerApi.Business.Tests.FoodAnalysis;

/// <summary>
/// Analiz, duzenleme ve onay akisi: dosya dogrulama, kota, ayni fotografin tekrar gonderimi, saglayici hatalari,
/// gecersiz model yaniti, besin degerlerinin kaynaklardan bulunmasi (model kalori vermez), eslesme olmamasi,
/// gramaj degisikligi, otomatik kayit olmamasi, sahiplik, mukerrer kayit korumasi ve maliyet kaydi.
/// Goruntu saglayicisi ve harici besin kaynaklari sahtedir; gercek API cagrilmaz.
/// </summary>
public class FoodAnalysisServiceTests
{
    private const long UserId = 42;
    private const long OtherUserId = 7;
    private const long RiceFoodId = 10;
    private const long LentilSoupFoodId = 13;

    // 2026-10-14 08:00 UTC = 11:00 Istanbul.
    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 10, 14, 8, 0, 0, TimeSpan.Zero));
    private readonly InMemoryUnitOfWork _uow = new();
    private readonly FakeImageProvider _provider = new();
    private readonly FakeNutritionSource _usda = new(FoodNutritionSource.Usda);
    private readonly FakeNutritionSource _off = new(FoodNutritionSource.OpenFoodFacts, q => new[] { q.Name });
    private readonly MemoryCache _memoryCache = new(new MemoryCacheOptions());
    private readonly Mock<IMerfitScoreService> _score = new();
    private readonly FoodAnalysisOptions _options = new() { DailyAnalysisLimitPerUser = 3, MaxRetries = 1 };
    private FoodAnalysisGate? _gate;

    public FoodAnalysisServiceTests()
    {
        _uow.Register<AiGenerationRequest>().Register<AiGenerationResult>().Register<Meal>().Register<MealItem>()
            .Register<FoodPhotoAnalysis>().Register<FoodPhotoAnalysisItem>().Register<FoodNutritionCacheEntry>();
        _uow.Set<Food>().AddRange(new[]
        {
            new Food { Id = RiceFoodId, Name = "Pirinç Pilavı", ServingSize = 100, ServingUnit = "g", Calories = 130, Protein = 2.7m, Carbs = 28, Fat = 0.3m },
            // Barkodlu urunler ve adet birimli besinler eslestirmeye aday degildir.
            new Food { Id = 11, Name = "Pirinç Pilavı", Barcode = "8690000000001", ServingSize = 100, ServingUnit = "g", Calories = 160, Protein = 3, Carbs = 30, Fat = 3 },
            new Food { Id = 12, Name = "Mantı", ServingSize = 1, ServingUnit = "porsiyon", Calories = 400, Protein = 15, Carbs = 50, Fat = 15 },
            new Food { Id = LentilSoupFoodId, Name = "Mercimek Çorbası", ServingSize = 250, ServingUnit = "g", Calories = 140, Protein = 8, Carbs = 20, Fat = 3 },
        });
        _usda.Results["turkish dumplings with yogurt"] = MantiCandidates();
    }

    private FoodAnalysisService CreateService() => new(
        _uow.Object,
        _provider,
        _gate ??= new FoodAnalysisGate(Options.Create(_options), _clock),
        Options.Create(_options),
        new FoodNutritionResolver(_uow.Object, new IExternalNutritionSource[] { _off, _usda }, _memoryCache, Options.Create(_options), _clock,
            NullLogger<FoodNutritionResolver>.Instance),
        _score.Object,
        _clock,
        NullLogger<FoodAnalysisService>.Instance);

    private Task<FoodAnalysisResultDto> Analyze(byte[]? image = null, long userId = UserId) =>
        CreateService().AnalyzeAsync(userId, new FoodImageUpload(image ?? UniqueJpeg(), "image/jpeg"));

    private static ConfirmFoodAnalysisRequest Confirm(params (int ItemId, decimal Grams)[] items) => new()
    {
        MealType = "Lunch",
        Date = new DateOnly(2026, 10, 14),
        Items = items.Select(i => new ConfirmFoodAnalysisItem { ItemId = i.ItemId, Grams = i.Grams }).ToList(),
    };

    private static string ModelJson(params string[] foods) =>
        $$"""{"containsFood": true, "imageQuality": "good", "mealName": "Test", "overallConfidence": 0.8, "foods": [{{string.Join(",", foods)}}]}""";

    private static string Food(string name, string english, decimal grams, string prep = "unknown", string state = "cooked",
        decimal confidence = 0.9m, string uncertainty = "low", string density = "medium") =>
        $$"""{"name": "{{name}}", "englishName": "{{english}}", "estimatedGrams": {{grams}}, "minGrams": {{grams}}, "maxGrams": {{grams}}, "preparationMethod": "{{prep}}", "cookingState": "{{state}}", "confidence": {{confidence}}, "portionUncertainty": "{{uncertainty}}", "energyDensity": "{{density}}"}""";

    // --- Dosya ve saglayici ---

    [Fact]
    public async Task EmptyPhoto_IsRejected_WithoutCallingProvider()
    {
        var ex = await Assert.ThrowsAsync<AppValidationException>(() => Analyze(Array.Empty<byte>()));

        Assert.Contains("boş", ex.Message);
        Assert.Empty(_provider.Requests);
        Assert.Empty(_uow.Set<AiGenerationRequest>());
    }

    [Fact]
    public async Task CorruptedOrUnsupportedFile_IsRejected_WithoutCallingProvider()
    {
        await Assert.ThrowsAsync<AppValidationException>(() => Analyze(Jpeg(withEnd: false)));
        await Assert.ThrowsAsync<AppValidationException>(() => Analyze("GIF89a and some more bytes to pass size check"u8.ToArray()));
        // Content-Type "image/jpeg" olsa da icerik metin.
        await Assert.ThrowsAsync<AppValidationException>(() => Analyze("{\"not\":\"an image\", \"padding\": \"..........\"}"u8.ToArray()));

        Assert.Empty(_provider.Requests);
    }

    [Fact]
    public async Task OversizedOrTinyPhoto_IsRejected()
    {
        _options.MaxImageBytes = 200;
        await Assert.ThrowsAsync<AppValidationException>(() => Analyze(Jpeg()));

        _options.MaxImageBytes = 4 * 1024 * 1024;
        var ex = await Assert.ThrowsAsync<AppValidationException>(() => Analyze(Jpeg(120, 90)));
        Assert.Contains("küçük", ex.Message);
        Assert.Empty(_provider.Requests);
    }

    [Fact]
    public async Task ProviderNotConfigured_Returns503()
    {
        _provider.Configured = false;

        await Assert.ThrowsAsync<ExternalServiceUnavailableException>(() => Analyze());
    }

    [Fact]
    public async Task ImageIsSentToProvider_WithDetectedMimeType_AndSchemaWithoutCalories()
    {
        _provider.Returns(ValidModelJson);

        await CreateService().AnalyzeAsync(UserId, new FoodImageUpload(Png(), "application/octet-stream"));

        var request = Assert.Single(_provider.Requests);
        Assert.Equal("image/png", request.MimeType);
        Assert.Equal(Png(), request.Image.ToArray());
        var schema = System.Text.Json.JsonSerializer.Serialize(request.ResponseSchema);
        Assert.Contains("englishName", schema);
        Assert.Contains("possibleIngredients", schema);
        Assert.DoesNotContain("calories", schema, StringComparison.OrdinalIgnoreCase);
    }

    // --- Senaryo 1-3, 8: tanima ve besin degeri hesabi ---

    [Fact]
    public async Task MultiItemPlate_ValuesComeFromCatalogAndUsda_NeverFromModel_AndNothingIsLogged()
    {
        _provider.Returns(ValidModelJson);

        var result = await Analyze();

        Assert.True(result.AnalysisId > 0);
        Assert.Equal(("Pilav ve mantı", "analyzed", true), (result.FoodName, result.Status, result.IsEstimate));

        var rice = result.Items[0];
        Assert.Equal((1, "Pirinç Pilavı", FoodAnalysisNutritionSources.Catalog, (long?)RiceFoodId), (rice.ItemId, rice.FoodName, rice.NutritionSource, rice.MatchedFoodId));
        // Toplam = 100 g degeri x gramaj / 100. Katalog: 130 kcal/100 g -> 180 g = 234 kcal.
        Assert.Equal((180m, 234m, 4.9m, 50.4m, 0.5m), (rice.Grams, rice.Calories, rice.Protein, rice.Carbs, rice.Fat));
        Assert.Equal(("white rice pilaf", "boiled", "cooked"), (rice.EnglishName, rice.PreparationMethod, rice.CookingState));
        Assert.Equal(new[] { "Pirinç", "Tereyağı" }, rice.PossibleIngredients);
        Assert.False(rice.NeedsPortionConfirmation);

        // Manti katalogda (adet birimli) eslesmez: USDA'nin pismis kaydi kullanilir, cig hamur kaydi degil.
        var manti = result.Items[1];
        Assert.Equal((FoodAnalysisNutritionSources.Usda, "Dumplings, meat-filled, with yogurt sauce, boiled"), (manti.NutritionSource, manti.MatchedFoodName));
        Assert.Equal((425m, 17.5m, 50m, 17.5m), (manti.Calories, manti.Protein, manti.Carbs, manti.Fat));
        Assert.Equal(("high", true, true, "medium"), (manti.PortionUncertainty, manti.NeedsPortionConfirmation, manti.MayContainHiddenFat, manti.ConfidenceLevel));

        Assert.Equal((430m, 659m), (result.Totals.Grams, result.Totals.Calories));
        Assert.True(result.NeedsPortionConfirmation);
        Assert.False(result.NeedsFoodSelection);
        Assert.Contains(result.Warnings, w => w.Contains("Yoğurtlu mantı") && w.Contains("yağ"));
        Assert.Contains(result.Warnings, w => w.Contains("Tanımlanamayan") && w.Contains("koyu renkli sos"));
        Assert.Equal(2, result.RemainingAnalyses);

        // Katalogda bulunan yiyecek icin dis kaynaga gidilmez; Open Food Facts'e (son kaynak) hic gidilmez.
        Assert.Equal(new[] { "turkish dumplings with yogurt" }, _usda.Searches);
        Assert.Empty(_off.Searches);

        // Analiz otomatik kaydedilmez.
        Assert.Empty(_uow.Set<Meal>());
        Assert.Empty(_uow.Set<MealItem>());
        _score.VerifyNoOtherCalls();

        var usage = Assert.Single(_uow.Set<AiGenerationRequest>());
        Assert.Equal((UserId, AiRequestType.FoodPhotoAnalysis, AiGenerationStatus.Completed), (usage.UserId, usage.Type, usage.Status));
        Assert.DoesNotContain("/9j/", usage.Prompt);
        var analysis = Assert.Single(_uow.Set<FoodPhotoAnalysis>());
        Assert.Equal((FoodPhotoAnalysisStatus.Analyzed, usage.Id, 64), (analysis.Status, analysis.AiGenerationRequestId, analysis.ImageSha256.Length));
        Assert.Equal(2, _uow.Set<FoodPhotoAnalysisItem>().Count);
    }

    [Fact]
    public async Task SingleTurkishDish_MatchesCatalogPerServingNormalisedTo100g()
    {
        // Katalog 250 g porsiyon basina 140 kcal -> 100 g = 56 kcal.
        _provider.Returns(ModelJson(Food("Mercimek çorbası", "red lentil soup", 300, "boiled", density: "low")));

        var item = Assert.Single((await Analyze()).Items);

        Assert.Equal((FoodAnalysisNutritionSources.Catalog, (long?)LentilSoupFoodId), (item.NutritionSource, item.MatchedFoodId));
        Assert.Equal((56m, 168m), (item.Per100g!.Calories, item.Calories));
    }

    [Fact]
    public async Task UsdaUnavailable_FallsBackToOpenFoodFacts_WithoutMixingSources()
    {
        _usda.Failure = new ExternalNutritionSourceException("USDA", "timeout");
        _off.Results["Lahmacun"] = new[] { new ExternalFoodCandidate("869000", "Lahmacun", "Open Food Facts", 235, 11, 30, 8) };
        _provider.Returns(ModelJson(Food("Lahmacun", "lahmacun turkish flatbread", 150, "baked", density: "high")));

        var item = Assert.Single((await Analyze()).Items);

        Assert.Equal(FoodAnalysisNutritionSources.OpenFoodFacts, item.NutritionSource);
        Assert.Equal((235m, 11m, 30m, 8m), (item.Per100g!.Calories, item.Per100g.Protein, item.Per100g.Carbs, item.Per100g.Fat));
        var stored = Assert.Single(_uow.Set<FoodPhotoAnalysisItem>());
        Assert.Equal((FoodNutritionSource.OpenFoodFacts, "869000"), (stored.Source, stored.ExternalId));
        // USDA hatasi "bulunamadi" olarak onbelleklenmez; OFF sonucu onbelleklenir.
        var cache = Assert.Single(_uow.Set<FoodNutritionCacheEntry>());
        Assert.Equal((FoodNutritionSource.OpenFoodFacts, true), (cache.Source, cache.Found));
    }

    // --- Senaryo 4, 5: bulanik / taninamayan ---

    [Fact]
    public async Task BlurryPhotoWithoutFood_Returns400WithBlurryMessage_AndCountsTowardQuota()
    {
        _provider.Returns("""{"containsFood": false, "imageQuality": "blurry", "mealName": "", "foods": [], "overallConfidence": 0.1}""");

        var ex = await Assert.ThrowsAsync<AppValidationException>(() => Analyze());

        Assert.Equal(FoodAnalysisService.BlurryMessage, ex.Message);
        Assert.Equal(AiGenerationStatus.Completed, Assert.Single(_uow.Set<AiGenerationRequest>()).Status);
        var failed = Assert.Single(_uow.Set<FoodPhotoAnalysis>());
        Assert.Equal((FoodPhotoAnalysisStatus.Failed, "no_food"), (failed.Status, failed.FailureReason));
    }

    [Fact]
    public async Task BlurryButRecognisable_ReturnsResultWithQualityWarning()
    {
        _provider.Returns(ValidModelJson.Replace("\"imageQuality\": \"good\"", "\"imageQuality\": \"blurry\""));

        var result = await Analyze();

        Assert.Equal("blurry", result.ImageQuality);
        Assert.Contains(result.Warnings, w => w.Contains("bulanık"));
    }

    [Fact]
    public async Task NoFoodInPhoto_Returns400()
    {
        _provider.Returns("""{"containsFood": false, "mealName": "", "foods": [], "overallConfidence": 0.1}""");

        var ex = await Assert.ThrowsAsync<AppValidationException>(() => Analyze());

        Assert.Equal(FoodAnalysisService.NoFoodMessage, ex.Message);
    }

    // --- Senaryo 12: eslesme yok ---

    [Fact]
    public async Task NoNutritionMatchAnywhere_ProducesNoValues_AndMustBeResolvedByUser()
    {
        _provider.Returns(ModelJson(Food("Ev yapımı sıkma", "homemade turkish wrap", 200, density: "high")));

        var result = await Analyze();

        var item = Assert.Single(result.Items);
        Assert.Equal((FoodAnalysisNutritionSources.None, true), (item.NutritionSource, item.NeedsFoodSelection));
        Assert.Null(item.Per100g);
        Assert.Null(item.Calories);
        Assert.True(result.NeedsFoodSelection);
        Assert.Equal(0m, result.Totals.Calories);
        Assert.Contains(result.Warnings, w => w.Contains("besin değeri bulunamadı"));
        // Bulunamayan sorgu kisa sureligine onbellege yazilir (dis servise tekrar gidilmez).
        Assert.All(_uow.Set<FoodNutritionCacheEntry>(), c => Assert.False(c.Found));

        // Degeri olmayan kalem onaylanamaz.
        var ex = await Assert.ThrowsAsync<AppValidationException>(() => CreateService().ConfirmAsync(UserId, result.AnalysisId, Confirm((1, 200))));
        Assert.Contains("besin değeri bulunamadı", ex.Message);
        Assert.Empty(_uow.Set<MealItem>());

        // Kullanici katalogdan secer -> degerler o besinden gelir, sonra onaylanabilir.
        var edited = await CreateService().UpdateItemsAsync(UserId, result.AnalysisId, new UpdateFoodAnalysisItemsRequest
        {
            Items = { new UpdateFoodAnalysisItem { ItemId = 1, Name = "Ev yapımı sıkma", Grams = 200, FoodId = RiceFoodId } },
        });
        Assert.Equal((FoodAnalysisNutritionSources.Catalog, 260m), (edited.Items[0].NutritionSource, edited.Items[0].Calories));
        await CreateService().ConfirmAsync(UserId, result.AnalysisId, Confirm((1, 200)));
        Assert.Equal(RiceFoodId, Assert.Single(_uow.Set<MealItem>()).FoodId);
    }

    [Fact]
    public async Task ExternalLookups_AreCached_AcrossAnalyses()
    {
        _provider.Returns(ValidModelJson).Returns(ValidModelJson);

        await Analyze();
        await Analyze();

        Assert.Single(_usda.Searches);
        Assert.Single(_uow.Set<FoodNutritionCacheEntry>());

        // Bellek onbellegi bos olsa da veritabani onbellegi kullanilir.
        _memoryCache.Clear();
        _provider.Returns(ValidModelJson);
        await Analyze();
        Assert.Single(_usda.Searches);
    }

    // --- Senaryo 6, 7: gramaj ve duzenleme ---

    [Fact]
    public async Task UserEditsGramsNameMethod_AddsAndRemovesItems_ServerRecalculates()
    {
        _provider.Returns(ValidModelJson);
        var analysis = await Analyze();
        _usda.Results["grilled chicken breast"] = new[] { new ExternalFoodCandidate("2", "Chicken breast, grilled, without skin", "Survey (FNDDS)", 165, 31, 0, 3.6m) };

        var edited = await CreateService().UpdateItemsAsync(UserId, analysis.AnalysisId, new UpdateFoodAnalysisItemsRequest
        {
            Items =
            {
                // Pilav: yalnizca gramaj degisti (yanlis gramaj tahmini duzeltildi).
                new UpdateFoodAnalysisItem { ItemId = 1, Name = "Pirinç Pilavı", Grams = 120 },
                // Manti silindi; yeni yiyecek eklendi.
                new UpdateFoodAnalysisItem { Name = "Izgara tavuk", EnglishName = "grilled chicken breast", PreparationMethod = "grilled", Grams = 150 },
            },
        });

        Assert.Equal(new[] { 1, 3 }, edited.Items.Select(i => i.ItemId));
        Assert.Equal((120m, 156m), (edited.Items[0].Grams, edited.Items[0].Calories));
        var chicken = edited.Items[1];
        Assert.Equal((FoodAnalysisNutritionSources.Usda, 248m, true, "cooked"), (chicken.NutritionSource, chicken.Calories, chicken.IsUserAdded, chicken.CookingState));
        Assert.Equal(404m, edited.Totals.Calories);
        Assert.Equal(2, _uow.Set<FoodPhotoAnalysisItem>().Count);
        Assert.Empty(_uow.Set<MealItem>());
        Assert.Single(_provider.Requests); // duzenleme AI cagrisi yapmaz

        // Pisirme yontemi degisince hal ve deger yeniden belirlenir; pismis kayit cig yiyecege eslestirilmez.
        _usda.Results["chicken breast"] = new[]
        {
            new ExternalFoodCandidate("2", "Chicken breast, grilled, without skin", "Survey (FNDDS)", 165, 31, 0, 3.6m),
            new ExternalFoodCandidate("1", "Chicken, breast, raw", "SR Legacy", 120, 22.5m, 0, 2.6m),
        };
        var raw = await CreateService().UpdateItemsAsync(UserId, analysis.AnalysisId, new UpdateFoodAnalysisItemsRequest
        {
            Items =
            {
                new UpdateFoodAnalysisItem { ItemId = 1, Name = "Pirinç Pilavı", Grams = 120 },
                new UpdateFoodAnalysisItem { ItemId = 3, Name = "Çiğ tavuk göğsü", EnglishName = "chicken breast", PreparationMethod = "raw", Grams = 150 },
            },
        });
        Assert.Equal(("raw", 120m), (raw.Items[1].CookingState, raw.Items[1].Per100g?.Calories));
    }

    [Fact]
    public async Task RenamedItem_IsRematched_AndOldModelHintsAreDropped()
    {
        _provider.Returns(ValidModelJson);
        var analysis = await Analyze();

        var edited = await CreateService().UpdateItemsAsync(UserId, analysis.AnalysisId, new UpdateFoodAnalysisItemsRequest
        {
            Items = { new UpdateFoodAnalysisItem { ItemId = 2, Name = "Mercimek çorbası", Grams = 300 } },
        });

        var soup = Assert.Single(edited.Items);
        Assert.Equal((2, FoodAnalysisNutritionSources.Catalog, (long?)LentilSoupFoodId), (soup.ItemId, soup.NutritionSource, soup.MatchedFoodId));
        Assert.Equal((false, (string?)null, (string?)null), (soup.MayContainHiddenFat, soup.Uncertainty, soup.EnglishName));
    }

    [Fact]
    public async Task UpdateItems_InvalidInput_IsRejected()
    {
        _provider.Returns(ValidModelJson);
        var analysis = await Analyze();
        var service = CreateService();

        await Assert.ThrowsAsync<AppValidationException>(() => service.UpdateItemsAsync(UserId, analysis.AnalysisId, new() { Items = { } }));
        await Assert.ThrowsAsync<AppValidationException>(() => service.UpdateItemsAsync(UserId, analysis.AnalysisId,
            new() { Items = { new UpdateFoodAnalysisItem { ItemId = 99, Name = "Pilav", Grams = 100 } } }));
        await Assert.ThrowsAsync<AppValidationException>(() => service.UpdateItemsAsync(UserId, analysis.AnalysisId,
            new() { Items = { new UpdateFoodAnalysisItem { ItemId = 1, Name = "Pilav", Grams = 100, PreparationMethod = "microwaved" } } }));
        await Assert.ThrowsAsync<AppValidationException>(() => service.UpdateItemsAsync(UserId, analysis.AnalysisId,
            new() { Items = { new UpdateFoodAnalysisItem { ItemId = 1, Name = "Pilav", Grams = 0 } } }));
        // Adet birimli besin gramla secilemez.
        await Assert.ThrowsAsync<AppValidationException>(() => service.UpdateItemsAsync(UserId, analysis.AnalysisId,
            new() { Items = { new UpdateFoodAnalysisItem { ItemId = 1, Name = "Pilav", Grams = 100, FoodId = 12 } } }));
        Assert.Equal(2, _uow.Set<FoodPhotoAnalysisItem>().Count);
    }

    // --- Senaryo 9: ogun kaydetme ---

    [Fact]
    public async Task Confirm_LogsSelectedItems_WithServerSideValues_AndConfirmedGrams()
    {
        _provider.Returns(ValidModelJson);
        var analysis = await Analyze();

        var response = await CreateService().ConfirmAsync(UserId, analysis.AnalysisId, Confirm((1, 200), (2, 300)));

        Assert.False(response.AlreadyLogged);
        Assert.Equal(2, response.Entries.Count);
        Assert.All(response.Entries, e => Assert.Equal("Öğle Yemeği", e.Type));

        var meal = Assert.Single(_uow.Set<Meal>());
        Assert.Equal((UserId, MealType.Lunch, new DateTime(2026, 10, 14, 0, 0, 0, DateTimeKind.Utc)), (meal.UserId, meal.MealType, meal.Date));

        var items = _uow.Set<MealItem>();
        Assert.Equal(2, items.Count);
        // Pilav: katalogdaki Food kullanilir (200 g = 2 porsiyon).
        var rice = items.Single(i => i.FoodId == RiceFoodId);
        Assert.Equal((2m, 260m, 5.4m, 56m, 0.6m), (rice.Quantity, rice.Calories, rice.Protein, rice.Carbs, rice.Fat));
        // Manti: USDA degerleriyle kullaniciya ait, aramada gorunmeyen bir Food olusturulur.
        var usdaFood = _uow.Set<Food>().Single(f => f.Brand == FoodAnalysisService.UsdaFoodBrand);
        Assert.Equal(("Yoğurtlu mantı", 100m, "g", 170m, (long?)UserId, (FoodCategory?)null), (usdaFood.Name, usdaFood.ServingSize, usdaFood.ServingUnit, usdaFood.Calories, usdaFood.CreatedUser, usdaFood.Category));
        var manti = items.Single(i => i.FoodId == usdaFood.Id);
        Assert.Equal((3m, 510m), (manti.Quantity, manti.Calories));

        var stored = Assert.Single(_uow.Set<FoodPhotoAnalysis>());
        Assert.Equal((FoodPhotoAnalysisStatus.Confirmed, "Lunch", new DateOnly(2026, 10, 14)), (stored.Status, stored.ConfirmedMealType, stored.ConfirmedDate));
        Assert.All(_uow.Set<FoodPhotoAnalysisItem>(), i => Assert.NotNull(i.MealItemId));

        _score.Verify(s => s.TryRefreshUserAsync(UserId, It.IsAny<CancellationToken>()), Times.Once);
        _uow.Mock.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _uow.Mock.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Confirm_OnlySelectedItemsAreLogged_WithChosenMealType()
    {
        _provider.Returns(ValidModelJson);
        var analysis = await Analyze();

        var response = await CreateService().ConfirmAsync(UserId, analysis.AnalysisId,
            new ConfirmFoodAnalysisRequest { MealType = "Snack", Date = new DateOnly(2026, 10, 14), Items = Confirm((1, 150)).Items });

        Assert.Equal("Atıştırmalık", Assert.Single(response.Entries).Type);
        Assert.Equal(RiceFoodId, Assert.Single(_uow.Set<MealItem>()).FoodId);
        Assert.DoesNotContain(_uow.Set<Food>(), f => f.Brand == FoodAnalysisService.UsdaFoodBrand);
    }

    // --- Senaryo 10: ayni istegin tekrari ---

    [Fact]
    public async Task SamePhotoResent_ReturnsPreviousAnalysis_WithoutNewAiCallOrQuota()
    {
        var photo = UniqueJpeg();
        _provider.Returns(ValidModelJson);
        var first = await Analyze(photo);

        var second = await Analyze(photo);

        Assert.Equal(first.AnalysisId, second.AnalysisId);
        Assert.True(second.Reused);
        Assert.Single(_provider.Requests);
        Assert.Equal(2, second.RemainingAnalyses);
        Assert.Single(_uow.Set<FoodPhotoAnalysis>());

        // Baska kullanicinin ayni fotografi kendi analizini alir.
        _provider.Returns(ValidModelJson);
        Assert.NotEqual(first.AnalysisId, (await Analyze(photo, OtherUserId)).AnalysisId);
    }

    [Fact]
    public async Task RepeatedConfirm_DoesNotCreateDuplicateMeals_AndReturnsFirstResult()
    {
        _provider.Returns(ValidModelJson);
        var analysis = await Analyze();
        var first = await CreateService().ConfirmAsync(UserId, analysis.AnalysisId, Confirm((1, 200), (2, 300)));

        var second = await CreateService().ConfirmAsync(UserId, analysis.AnalysisId, Confirm((1, 999), (2, 999)));

        Assert.True(second.AlreadyLogged);
        Assert.Equal(first.Entries.Select(e => (e.Id, e.Name, e.Calories)), second.Entries.Select(e => (e.Id, e.Name, e.Calories)));
        Assert.Equal(2, _uow.Set<MealItem>().Count);
        _score.Verify(s => s.TryRefreshUserAsync(UserId, It.IsAny<CancellationToken>()), Times.Once);

        // Onaylanmis analiz duzenlenemez.
        await Assert.ThrowsAsync<ConflictException>(() => CreateService().UpdateItemsAsync(UserId, analysis.AnalysisId,
            new() { Items = { new UpdateFoodAnalysisItem { ItemId = 1, Name = "Pilav", Grams = 100 } } }));
    }

    [Fact]
    public async Task ConcurrentConfirm_LosingRequestCreatesNothing()
    {
        _provider.Returns(ValidModelJson);
        var analysis = await Analyze();
        _uow.Mock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new DbUpdateConcurrencyException("conflict"));

        var response = await CreateService().ConfirmAsync(UserId, analysis.AnalysisId, Confirm((1, 200)));

        Assert.True(response.AlreadyLogged);
        Assert.Empty(_uow.Set<MealItem>());
        _uow.Mock.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _score.VerifyNoOtherCalls();
    }

    // --- Senaryo 11: Gemini hatasi ---

    [Fact]
    public async Task ModelError_Returns503_RecordsFailure_AndDoesNotConsumeQuota()
    {
        _provider
            .Throws(new NutritionAiProviderException("Fake", NutritionAiFailureKind.Transient, 500))
            .Throws(new NutritionAiProviderException("Fake", NutritionAiFailureKind.Transient, 502));

        var ex = await Assert.ThrowsAsync<ExternalServiceUnavailableException>(() => Analyze());

        Assert.Equal(FoodAnalysisService.UnavailableMessage, ex.Message);
        Assert.Equal(2, _provider.Requests.Count); // 1 ek deneme
        Assert.Equal(AiGenerationStatus.Failed, Assert.Single(_uow.Set<AiGenerationRequest>()).Status);
        var failed = Assert.Single(_uow.Set<FoodPhotoAnalysis>());
        Assert.Equal((FoodPhotoAnalysisStatus.Failed, "provider_error"), (failed.Status, failed.FailureReason));
        Assert.Empty(_uow.Set<MealItem>());

        // Basarisiz analiz kotadan dusmez.
        _provider.Returns(ValidModelJson);
        Assert.Equal(2, (await Analyze()).RemainingAnalyses);
    }

    [Fact]
    public async Task Timeout_Returns503WithTimeoutMessage_WithoutRetry()
    {
        _provider.Throws(new NutritionAiProviderException("Fake", NutritionAiFailureKind.Timeout));

        var ex = await Assert.ThrowsAsync<ExternalServiceUnavailableException>(() => Analyze());

        Assert.Equal(FoodAnalysisService.TimeoutMessage, ex.Message);
        Assert.Single(_provider.Requests);
    }

    [Fact]
    public async Task ProviderQuota_Returns503WithRetryAfter_AndPausesFurtherCalls()
    {
        _provider.Throws(new NutritionAiProviderException("Fake", NutritionAiFailureKind.RateLimited, 429, TimeSpan.FromSeconds(20)));

        var first = await Assert.ThrowsAsync<ExternalServiceUnavailableException>(() => Analyze());
        Assert.Equal(TimeSpan.FromSeconds(20), first.RetryAfter);

        var second = await Assert.ThrowsAsync<ExternalServiceUnavailableException>(() => Analyze());
        Assert.Equal(FoodAnalysisService.BusyMessage, second.Message);
        Assert.Single(_provider.Requests);

        _clock.Now = _clock.Now.AddSeconds(21);
        _provider.Returns(ValidModelJson);
        await Analyze();
        Assert.Equal(2, _provider.Requests.Count);
    }

    [Theory]
    [InlineData("tamamen serbest metin: tabakta pilav var")]
    [InlineData("{\"containsFood\": true, \"foods\": [{\"name\": \"Pilav\"}]}")]
    [InlineData("")]
    public async Task InvalidModelJson_Returns503_AndCreatesNoAnalysisToConfirm(string json)
    {
        _provider.Returns(json);

        var ex = await Assert.ThrowsAsync<ExternalServiceUnavailableException>(() => Analyze());

        Assert.Equal(FoodAnalysisService.InvalidResultMessage, ex.Message);
        Assert.Equal(AiGenerationStatus.Failed, Assert.Single(_uow.Set<AiGenerationRequest>()).Status);
        var failed = Assert.Single(_uow.Set<FoodPhotoAnalysis>());
        // Yanit geldigi icin harcanan token maliyet raporunda gorunur.
        Assert.Equal((FoodPhotoAnalysisStatus.Failed, 1200, 300), (failed.Status, failed.InputTokens, failed.OutputTokens));
        Assert.Empty(_uow.Set<FoodPhotoAnalysisItem>());

        await Assert.ThrowsAsync<AppValidationException>(() => CreateService().ConfirmAsync(UserId, failed.Id, Confirm((1, 100))));
        Assert.Empty(_uow.Set<MealItem>());
    }

    [Fact]
    public async Task RefusedBySafetyFilter_Returns400()
    {
        _provider.Returns(string.Empty, refused: true);

        var ex = await Assert.ThrowsAsync<AppValidationException>(() => Analyze());

        Assert.Equal(FoodAnalysisService.RefusedMessage, ex.Message);
    }

    // --- Senaryo 13: baska kullanicinin analizi ---

    [Fact]
    public async Task ForeignOrUnknownAnalysis_Returns404_ForEveryOperation()
    {
        _provider.Returns(ValidModelJson);
        var analysis = await Analyze(userId: OtherUserId);
        var service = CreateService();

        await Assert.ThrowsAsync<NotFoundException>(() => service.GetAsync(UserId, analysis.AnalysisId));
        await Assert.ThrowsAsync<NotFoundException>(() => service.UpdateItemsAsync(UserId, analysis.AnalysisId,
            new() { Items = { new UpdateFoodAnalysisItem { ItemId = 1, Name = "Pilav", Grams = 100 } } }));
        await Assert.ThrowsAsync<NotFoundException>(() => service.ConfirmAsync(UserId, analysis.AnalysisId, Confirm((1, 100))));
        await Assert.ThrowsAsync<NotFoundException>(() => service.ConfirmAsync(UserId, 123456, Confirm((1, 100))));
        Assert.Empty((await service.GetHistoryAsync(UserId, 1, 20)).Items);
        Assert.Empty(_uow.Set<MealItem>());
        Assert.Equal(2, _uow.Set<FoodPhotoAnalysisItem>().Count);
    }

    [Fact]
    public async Task Confirm_UnknownOrDuplicateItem_IsRejected()
    {
        _provider.Returns(ValidModelJson);
        var analysis = await Analyze();

        await Assert.ThrowsAsync<AppValidationException>(() => CreateService().ConfirmAsync(UserId, analysis.AnalysisId, Confirm((9, 100))));
        await Assert.ThrowsAsync<AppValidationException>(() => CreateService().ConfirmAsync(UserId, analysis.AnalysisId, Confirm((1, 100), (1, 50))));
        await Assert.ThrowsAsync<AppValidationException>(() => CreateService().ConfirmAsync(UserId, analysis.AnalysisId, new ConfirmFoodAnalysisRequest { MealType = "Brunch", Items = Confirm((1, 100)).Items }));
        Assert.Empty(_uow.Set<MealItem>());
        Assert.Equal(FoodPhotoAnalysisStatus.Analyzed, _uow.Set<FoodPhotoAnalysis>().Single().Status);
    }

    [Fact]
    public async Task Confirm_ExpiredAnalysis_IsRejected()
    {
        _provider.Returns(ValidModelJson);
        var analysis = await Analyze();
        _clock.Now = _clock.Now.AddHours(25);

        var ex = await Assert.ThrowsAsync<AppValidationException>(() => CreateService().ConfirmAsync(UserId, analysis.AnalysisId, Confirm((1, 100))));

        Assert.Contains("süresi doldu", ex.Message);
        Assert.Empty(_uow.Set<MealItem>());
    }

    [Fact]
    public async Task Confirm_FailureWhileLogging_RollsBack()
    {
        _provider.Returns(ValidModelJson);
        var analysis = await Analyze();
        _uow.Mock.Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new DbUpdateException("db down"));

        await Assert.ThrowsAsync<DbUpdateException>(() => CreateService().ConfirmAsync(UserId, analysis.AnalysisId, Confirm((1, 100))));

        _uow.Mock.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _score.Verify(s => s.TryRefreshUserAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // --- Kota, durum, gecmis, maliyet ---

    [Fact]
    public async Task DailyQuota_IsEnforcedPerUser()
    {
        for (var i = 0; i < 3; i++)
        {
            _provider.Returns(ValidModelJson);
            await Analyze();
        }

        var ex = await Assert.ThrowsAsync<TooManyRequestsException>(() => Analyze());
        Assert.NotNull(ex.RetryAfter);
        Assert.Equal(3, _provider.Requests.Count);

        _provider.Returns(ValidModelJson);
        Assert.Equal(2, (await Analyze(userId: OtherUserId)).RemainingAnalyses);

        _clock.Now = _clock.Now.AddHours(24).AddMinutes(1);
        _provider.Returns(ValidModelJson);
        await Analyze();
    }

    [Fact]
    public async Task Status_ReportsRemainingQuotaAndTierSpecificNotice_WithoutCallingProvider()
    {
        var status = await CreateService().GetStatusAsync(UserId);
        Assert.True(status.Enabled);
        Assert.Equal((3, 3), (status.DailyLimit, status.RemainingAnalyses));
        // Ucretli katman (varsayilan): icerigin urun gelistirmede kullanilacagi soylenmez.
        Assert.Equal(FoodAnalysisOptions.PaidDataNotice, status.DataNotice);

        _options.Gemini.Paid = false;
        Assert.Equal(FoodAnalysisOptions.FreeDataNotice, (await CreateService().GetStatusAsync(UserId)).DataNotice);

        _provider.Returns(ValidModelJson);
        await Analyze();
        Assert.Equal(2, (await CreateService().GetStatusAsync(UserId)).RemainingAnalyses);
        Assert.Single(_provider.Requests);

        _provider.Configured = false;
        Assert.False((await CreateService().GetStatusAsync(UserId)).Enabled);
    }

    [Fact]
    public async Task CostIsEstimatedFromConfiguredPrices_AndStored()
    {
        _provider.Returns(ValidModelJson);
        _options.Pricing["fake-vision"] = new FoodAnalysisModelPrice { InputPerMillionUsd = 0.10m, OutputPerMillionUsd = 0.40m };

        await Analyze();

        var analysis = Assert.Single(_uow.Set<FoodPhotoAnalysis>());
        // 1200 * 0.10 / 1M + 300 * 0.40 / 1M = 0.00024 USD
        Assert.Equal((1200, 300, 0.00024m, true, "fake-vision"), (analysis.InputTokens, analysis.OutputTokens, analysis.EstimatedCostUsd, analysis.IsPaidTier, analysis.Model));
    }

    [Theory]
    [InlineData("gemini-2.5-flash-lite", 0.00024)]
    [InlineData("models/gemini-2.5-flash-lite-001", 0.00024)]
    [InlineData("gemini-2.5-flash", 0.00111)]
    public void EstimateCost_UsesLongestMatchingModelPrefix(string model, double expected)
    {
        Assert.Equal((decimal)expected, new FoodAnalysisOptions().EstimateCostUsd(model, 1200, 300));
        Assert.Null(new FoodAnalysisOptions().EstimateCostUsd("unknown-model", 1200, 300));
        Assert.Equal(0m, new FoodAnalysisOptions { Gemini = { Paid = false } }.EstimateCostUsd(model, 1200, 300));
    }

    [Fact]
    public async Task History_ListsOwnAnalyses_NewestFirst_WithConfirmState()
    {
        _provider.Returns(ValidModelJson);
        var first = await Analyze();
        await CreateService().ConfirmAsync(UserId, first.AnalysisId, Confirm((1, 200)));
        _clock.Now = _clock.Now.AddMinutes(5);
        _provider.Returns(ValidModelJson);
        var second = await Analyze();

        var history = await CreateService().GetHistoryAsync(UserId, 1, 20);

        Assert.Equal(new[] { second.AnalysisId, first.AnalysisId }, history.Items.Select(h => h.AnalysisId));
        Assert.Equal(("analyzed", true), (history.Items[0].Status, history.Items[0].CanConfirm));
        Assert.Equal(("confirmed", false, "Lunch", "2026-10-14", 1, 260m),
            (history.Items[1].Status, history.Items[1].CanConfirm, history.Items[1].MealType, history.Items[1].Date, history.Items[1].ItemCount, history.Items[1].Calories));

        // Kaldigi yerden devam: analiz tekrar okunabilir.
        Assert.Equal(2, (await CreateService().GetAsync(UserId, second.AnalysisId)).Items.Count);
    }

    [Fact]
    public async Task PhotoAnalysisFoods_AreHiddenFromCatalogSearch()
    {
        _provider.Returns(ValidModelJson);
        var analysis = await Analyze();
        await CreateService().ConfirmAsync(UserId, analysis.AnalysisId, Confirm((2, 250)));
        _uow.Set<Food>().Add(new Food { Id = 99, Name = "Mantı eski", Brand = FoodAnalysisService.EstimatedFoodBrand, ServingSize = 100, ServingUnit = "g" });

        var search = await new FoodService(_uow.Object, Mock.Of<IFoodProductLookup>())
            .SearchFoodsAsync(new() { Search = "mantı" });

        Assert.Equal(new[] { "Mantı" }, search.Items.Select(i => i.Name));
    }

    [Fact]
    public async Task OldUnconfirmedItems_ArePurgedAfterRetention_CostRecordStays()
    {
        _options.ResultRetentionDays = 30;
        _provider.Returns(ValidModelJson);
        await Analyze();
        Assert.Equal(2, _uow.Set<FoodPhotoAnalysisItem>().Count);

        _clock.Now = _clock.Now.AddDays(31);
        _provider.Returns(ValidModelJson);
        await Analyze();

        Assert.Equal(2, _uow.Set<FoodPhotoAnalysisItem>().Count); // yalnizca yeni analizin kalemleri
        Assert.Equal(2, _uow.Set<FoodPhotoAnalysis>().Count);
    }
}
