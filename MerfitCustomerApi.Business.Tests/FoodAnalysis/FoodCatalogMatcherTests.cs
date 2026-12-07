using MerfitCustomerApi.Business.Services.FoodAnalysis;
using MerfitCustomerApi.Business.Services.FoodAnalysis.Nutrition;
using Xunit;

namespace MerfitCustomerApi.Business.Tests.FoodAnalysis;

/// <summary>Katalog ve harici aday eslestirmesi: ad benzerligi, cig/pismis hali ve enerji sinifi.</summary>
public class FoodCatalogMatcherTests
{
    private static readonly IReadOnlyList<CatalogFoodCandidate> Catalog = new[]
    {
        Candidate(1, "Pirinç Pilavı", 130),
        Candidate(2, "Tavuk Suyu", 15),
        Candidate(3, "Izgara Tavuk Göğsü", 165),
        Candidate(4, "Bulgur Pilavı", 120),
        Candidate(5, "Çiğ Pirinç", 360),
    };

    private static CatalogFoodCandidate Candidate(long id, string name, decimal kcal) =>
        new(id, name, FoodCatalogMatcher.Normalize(name), kcal, 3, 20, 2);

    private static NutritionQuery Query(string name, string generic, string density = "medium", string state = "cooked", string prep = "unknown", string? english = null) =>
        new(name, generic, english, prep, state, density);

    [Fact]
    public void Normalize_FoldsTurkishCharactersAndPunctuation()
    {
        Assert.Equal("pirinc pilavi 100 g", FoodCatalogMatcher.Normalize("  Pirinç PİLAVI (100 g) "));
        Assert.Equal("izgara tavuk gogsu", FoodCatalogMatcher.Normalize("Izgara Tavuk Göğsü"));
    }

    [Fact]
    public void ExactNameIgnoringCaseAndDiacritics_Matches()
    {
        Assert.Equal(1, FoodCatalogMatcher.FindBestMatch(Query("Pirinc pilavi", "pirinç pilavı"), Catalog)?.FoodId);
    }

    [Fact]
    public void AllCatalogWordsContained_Matches()
    {
        Assert.Equal(3, FoodCatalogMatcher.FindBestMatch(Query("Izgara tavuk göğsü dilimleri", "ızgara tavuk göğsü", prep: "grilled"), Catalog)?.FoodId);
    }

    [Fact]
    public void IncompatibleEnergyClass_IsNotMatched()
    {
        // "Tavuk" kelimesi ortak ama tavuk suyu (15 kcal) "medium" enerji sinifindaki bir yemekle uyusmuyor.
        Assert.Null(FoodCatalogMatcher.FindBestMatch(Query("Tavuk sote", "tavuk suyu"), new[] { Catalog[1] }));
    }

    [Fact]
    public void CookedFood_IsNotMatchedToRawCatalogEntry()
    {
        // Pismis pirinc (pilav) cig pirincin degerleriyle hesaplanmaz.
        Assert.Null(FoodCatalogMatcher.FindBestMatch(Query("Pirinç", "pirinç", density: "high"), new[] { Catalog[4] }));
        Assert.Equal(5, FoodCatalogMatcher.FindBestMatch(Query("Pirinç", "pirinç", density: "very_high", state: "raw"), new[] { Catalog[4] })?.FoodId);
    }

    [Fact]
    public void UnrelatedName_IsNotMatched()
    {
        Assert.Null(FoodCatalogMatcher.FindBestMatch(Query("Yoğurtlu mantı", "mantı"), Catalog));
    }

    [Fact]
    public void External_PrefersStateCompatibleAndConsistentCandidate()
    {
        var query = Query("Izgara tavuk", "tavuk göğsü", prep: "grilled", english: "grilled chicken breast");
        var candidates = new[]
        {
            new ExternalFoodCandidate("1", "Chicken, broilers or fryers, breast, meat only, raw", "SR Legacy", 120, 22.5m, 0, 2.6m),
            new ExternalFoodCandidate("2", "Chicken breast, grilled, without skin", "Survey (FNDDS)", 165, 31, 0, 3.6m),
            // Tutarsiz veri (Atwater): elenir.
            new ExternalFoodCandidate("3", "Chicken breast grilled", "Survey (FNDDS)", 600, 31, 0, 3.6m),
            // Eksik deger: elenir (deger uretilmez).
            new ExternalFoodCandidate("4", "Grilled chicken breast", "Foundation", 165, null, 0, 3.6m),
        };

        Assert.Equal("2", FoodCatalogMatcher.FindBestExternalMatch(query, "grilled chicken breast", candidates)?.ExternalId);
    }

    [Fact]
    public void External_NoRelevantCandidate_ReturnsNull()
    {
        var query = Query("Lahmacun", "lahmacun", density: "high", english: "lahmacun turkish flatbread with minced meat");
        var candidates = new[] { new ExternalFoodCandidate("9", "Apples, raw, with skin", "Foundation", 52, 0.3m, 14, 0.2m) };

        Assert.Null(FoodCatalogMatcher.FindBestExternalMatch(query, query.EnglishName!, candidates));
    }

    [Theory]
    [InlineData(null, 15, true)]
    [InlineData("medium", 15, false)]
    [InlineData("medium", 165, true)]
    [InlineData("very_low", 300, false)]
    [InlineData("very_high", 580, true)]
    public void EnergyClass_IsCoarseAndTolerant(string? density, int kcal, bool expected)
    {
        Assert.Equal(expected, NutritionValueGuard.IsEnergyCompatible(density, kcal));
    }
}
