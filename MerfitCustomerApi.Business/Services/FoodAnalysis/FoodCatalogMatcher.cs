using System.Globalization;
using System.Text;
using MerfitCustomerApi.Business.Services.FoodAnalysis.Nutrition;

namespace MerfitCustomerApi.Business.Services.FoodAnalysis;

/// <summary>
/// Tanınan yemegi besin katalogundaki (Food) kayitla ya da harici kaynak adaylariyla eslestirir.
/// - Turkce karakterler ve buyuk/kucuk harf farki yok sayilir; tam ad eslesmesi ya da kelime ortusmesi aranir.
/// - Cig/pismis hali celisen aday elenir (orn. pismis pilav -> "çiğ pirinç", "cooked" tavuk -> "raw" tavuk).
/// - Adayin kcal degeri modelin kaba enerji yogunlugu sinifiyla uyusmuyorsa elenir (orn. "tavuk" -> "tavuk suyu").
/// Model sayisal kalori vermez; sinif yalnizca hatali eslesmeyi elemek icin kullanilir.
/// </summary>
public static class FoodCatalogMatcher
{
    /// <summary>Kelime ortusmesi icin en dusuk skor (0-1).</summary>
    public const double MinScore = 0.6;

    /// <summary>Harici kaynaklarda (daha uzun, Ingilizce tanimlar) en dusuk skor.</summary>
    public const double MinExternalScore = 0.55;

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "ve", "ile", "bir", "porsiyon", "tabak", "kase", "dilim", "adet", "ev", "yapimi", "usulu", "sade",
        "and", "with", "of", "the", "or", "in", "a", "an", "ns", "nfs", "to", "as", "from", "made", "type", "style",
        "plain", "home", "homemade", "prepared", "fat", "added", "not", "no", "without",
    };

    private static readonly HashSet<string> RawWords = new(StringComparer.Ordinal) { "cig", "raw", "uncooked" };

    private static readonly HashSet<string> CookedWords = new(StringComparer.Ordinal)
    {
        "haslanmis", "haslama", "pismis", "izgara", "kizartma", "kizarmis", "firin", "firinda", "kavrulmus", "bugulama",
        "sote", "kozlenmis", "yahni", "guvec", "pilav", "pilavi", "corba", "corbasi",
        "cooked", "boiled", "grilled", "fried", "baked", "roasted", "steamed", "braised", "stewed", "broiled", "sauteed",
        "poached", "scrambled", "toasted", "microwaved", "simmered", "stir",
    };

    /// <summary>Pisirme yontemi -> aday adinda aranan kelimeler (Turkce ve Ingilizce, normalize).</summary>
    private static readonly Dictionary<string, string[]> PreparationWords = new(StringComparer.Ordinal)
    {
        ["boiled"] = new[] { "haslanmis", "haslama", "boiled", "simmered", "poached" },
        ["grilled"] = new[] { "izgara", "grilled", "broiled" },
        ["fried"] = new[] { "kizartma", "kizarmis", "fried" },
        ["baked"] = new[] { "firin", "firinda", "baked" },
        ["roasted"] = new[] { "kavrulmus", "kozlenmis", "firin", "roasted" },
        ["steamed"] = new[] { "bugulama", "steamed" },
        ["sauteed"] = new[] { "sote", "sauteed", "stir" },
        ["stewed"] = new[] { "yahni", "guvec", "stewed", "braised" },
        ["raw"] = new[] { "cig", "raw" },
    };

    public static CatalogFoodCandidate? FindBestMatch(NutritionQuery query, IReadOnlyList<CatalogFoodCandidate> catalog)
    {
        if (catalog.Count == 0) return null;

        var names = new[] { query.GenericName, query.Name }
            .Select(Normalize)
            .Where(n => n.Length > 0)
            .Distinct()
            .ToList();
        if (names.Count == 0) return null;

        CatalogFoodCandidate? best = null;
        var bestScore = 0d;
        foreach (var food in catalog)
        {
            if (!NutritionValueGuard.IsEnergyCompatible(query.EnergyDensity, food.CaloriesPer100g)) continue;
            if (!IsStateCompatible(query.CookingState, food.NormalizedName)) continue;

            var score = names.Max(name => Score(name, food.NormalizedName)) + PreparationBonus(query.PreparationMethod, food.NormalizedName);
            // Esit skorda daha kisa (daha genel) katalog adi tercih edilir: "pilav" ~ "pirinç pilavı" yerine.
            if (score > bestScore || (score == bestScore && best is not null && food.NormalizedName.Length < best.NormalizedName.Length))
            {
                best = food;
                bestScore = score;
            }
        }

        return bestScore >= MinScore ? best : null;
    }

    /// <summary>
    /// Harici kaynak adaylari arasindan en iyisini secer. Adayin degerleri eksik ya da tutarsizsa, hali celisiyorsa
    /// veya enerji sinifina uymuyorsa elenir. Skor esitse daha kisa (daha genel) tanim secilir.
    /// </summary>
    public static ExternalFoodCandidate? FindBestExternalMatch(
        NutritionQuery query, string term, IReadOnlyList<ExternalFoodCandidate> candidates)
    {
        var queryText = Normalize(term);
        if (queryText.Length == 0) return null;

        ExternalFoodCandidate? best = null;
        var bestScore = 0d;
        var bestLength = int.MaxValue;
        foreach (var candidate in candidates)
        {
            if (candidate.CaloriesPer100g is not { } kcal || candidate.ProteinPer100g is not { } protein
                || candidate.CarbsPer100g is not { } carbs || candidate.FatPer100g is not { } fat)
            {
                continue;
            }
            if (!NutritionValueGuard.IsPlausible(kcal, protein, carbs, fat)) continue;
            if (!NutritionValueGuard.IsEnergyCompatible(query.EnergyDensity, kcal)) continue;

            var name = Normalize(candidate.Name);
            if (!IsStateCompatible(query.CookingState, name)) continue;

            var score = CoverageScore(queryText, name) + PreparationBonus(query.PreparationMethod, name);
            var length = Tokens(name).Count;
            if (score > bestScore || (score == bestScore && length < bestLength))
            {
                best = candidate;
                bestScore = score;
                bestLength = length;
            }
        }

        return bestScore >= MinExternalScore ? best : null;
    }

    /// <summary>Cig yiyecege pismis aday, pismis yiyecege cig aday eslestirilmez. Hal bilinmiyorsa kontrol yapilmaz.</summary>
    public static bool IsStateCompatible(string cookingState, string normalizedName)
    {
        var tokens = Tokens(normalizedName, keepStopWords: true);
        return cookingState switch
        {
            "raw" => !tokens.Overlaps(CookedWords),
            "cooked" => !tokens.Overlaps(RawWords),
            _ => true,
        };
    }

    private static double PreparationBonus(string preparationMethod, string normalizedName)
    {
        if (!PreparationWords.TryGetValue(preparationMethod, out var words)) return 0;
        var tokens = Tokens(normalizedName, keepStopWords: true);
        return words.Any(tokens.Contains) ? 0.1 : 0;
    }

    private static double Score(string name, string catalogName)
    {
        if (name == catalogName) return 1;

        var a = Tokens(name);
        var b = Tokens(catalogName);
        if (a.Count == 0 || b.Count == 0) return 0;

        var common = a.Intersect(b).Count();
        if (common == 0) return 0;
        // Jaccard benzerligi; katalog adinin tum kelimeleri modelin adinda geciyorsa kuvvetli eslesme sayilir.
        var jaccard = (double)common / a.Union(b).Count();
        return common == b.Count ? Math.Max(jaccard, 0.75) : jaccard;
    }

    /// <summary>
    /// Harici tanimlar uzun ve virgullu oldugu icin ("Chicken, broilers or fryers, breast, meat only, cooked, roasted")
    /// sorgu kelimelerinin ne kadarinin adayda gectigine (kapsama) agirlik verilir; fazla kelimeler hafif cezalandirilir.
    /// </summary>
    private static double CoverageScore(string query, string candidate)
    {
        var q = Tokens(query);
        var c = Tokens(candidate);
        if (q.Count == 0 || c.Count == 0) return 0;
        var common = q.Intersect(c).Count();
        if (common == 0) return 0;
        var coverage = (double)common / q.Count;
        var precision = (double)common / c.Count;
        return 0.8 * coverage + 0.2 * precision;
    }

    /// <summary>
    /// Kelime kumesi. Benzerlik hesabinda durak kelimeler ve "çiğ/raw" niteleyicisi sayilmaz (hal ayrica kontrol
    /// edilir: "Pirinç" + raw ~ "Çiğ Pirinç"); hal kontrolunde (keepStopWords) hepsi tutulur.
    /// </summary>
    private static HashSet<string> Tokens(string normalized, bool keepStopWords = false) => normalized
        .Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Where(t => t.Length > 1 && (keepStopWords || (!StopWords.Contains(t) && !RawWords.Contains(t))))
        .Select(Stem)
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>Ingilizce cogul eki: "breasts" -> "breast", "eggs" -> "egg" (kisa kelimelere dokunulmaz).</summary>
    private static string Stem(string token) =>
        token.Length > 3 && token.EndsWith('s') && !token.EndsWith("ss", StringComparison.Ordinal) ? token[..^1] : token;

    /// <summary>Turkce harfleri ASCII karsiliklarina indirger, noktalamayi atar: "Pirinç Pilavı (100 g)" -> "pirinc pilavi 100 g".</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var lower = text.Trim().ToLower(CultureInfo.GetCultureInfo("tr-TR"));
        var builder = new StringBuilder(lower.Length);
        foreach (var ch in lower)
        {
            var mapped = ch switch
            {
                'ç' => 'c',
                'ğ' => 'g',
                'ı' => 'i',
                'ö' => 'o',
                'ş' => 's',
                'ü' => 'u',
                'â' => 'a',
                'î' => 'i',
                'û' => 'u',
                _ => ch,
            };
            builder.Append(char.IsLetterOrDigit(mapped) ? mapped : ' ');
        }
        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}

/// <summary>Eslestirmeye aday katalog besini; degerler 100 g icin normalize edilmistir.</summary>
public sealed record CatalogFoodCandidate(
    long FoodId,
    string Name,
    string NormalizedName,
    decimal CaloriesPer100g,
    decimal ProteinPer100g,
    decimal CarbsPer100g,
    decimal FatPer100g);
