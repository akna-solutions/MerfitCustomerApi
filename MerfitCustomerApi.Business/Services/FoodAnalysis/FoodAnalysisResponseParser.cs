using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MerfitCustomerApi.Business.Services.FoodAnalysis;

/// <summary>
/// Goruntu modelinin yapilandirilmis ciktisini dogrular. Modelin serbest metni hicbir zaman kullaniciya ya da
/// veritabanina gitmez; yalnizca semaya uyan, aralik ve tutarlilik kontrollerinden gecen alanlar kullanilir.
/// Gecersiz tek bir kalem atlanir ve uyari eklenir; yanit butunuyle okunamiyorsa
/// <see cref="FoodAnalysisInvalidResponseException"/> firlatilir.
/// </summary>
public static class FoodAnalysisResponseParser
{
    public const int MaxNameLength = 80;
    public const decimal MaxGrams = 3000m;
    private const int MaxUnidentified = 5;
    private const int MaxIngredients = 6;

    public static ParsedFoodAnalysis Parse(string json, int maxItems)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(StripCodeFence(json), new JsonDocumentOptions { MaxDepth = 16 });
        }
        catch (JsonException ex)
        {
            throw new FoodAnalysisInvalidResponseException("invalid_json", ex);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new FoodAnalysisInvalidResponseException("root_not_object");
            }
            if (!root.TryGetProperty("containsFood", out var containsFoodElement)
                || containsFoodElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw new FoodAnalysisInvalidResponseException("missing_containsFood");
            }

            var warnings = new List<string>();
            var items = new List<ParsedFoodItem>();
            var rawItemCount = 0;
            // Sema "foods" der; eski/yanlis bicimde "items" de kabul edilir.
            if (root.TryGetProperty("foods", out var itemsElement) || root.TryGetProperty("items", out itemsElement))
            {
                if (itemsElement.ValueKind != JsonValueKind.Array)
                {
                    throw new FoodAnalysisInvalidResponseException("items_not_array");
                }
                foreach (var element in itemsElement.EnumerateArray())
                {
                    rawItemCount++;
                    if (items.Count >= maxItems) continue;
                    if (TryParseItem(element) is { } item) items.Add(item);
                }
            }

            var invalidCount = Math.Min(rawItemCount, maxItems) - items.Count;
            if (invalidCount > 0)
            {
                warnings.Add(invalidCount == 1
                    ? "Bir yiyeceğin bilgileri eksik ya da tutarsız geldiği için listeden çıkarıldı."
                    : $"{invalidCount} yiyeceğin bilgileri eksik ya da tutarsız geldiği için listeden çıkarıldı.");
            }
            if (rawItemCount > maxItems)
            {
                warnings.Add($"Fotoğrafta çok sayıda yiyecek var; yalnızca ilk {maxItems} tanesi listelendi.");
            }

            var containsFood = containsFoodElement.GetBoolean();
            if (containsFood && rawItemCount > 0 && items.Count == 0)
            {
                // Model yiyecek buldugunu soyleyip hicbir gecerli kalem vermediyse sonuc guvenilmez.
                throw new FoodAnalysisInvalidResponseException("no_valid_items");
            }

            var unidentified = new List<string>();
            if (root.TryGetProperty("unidentifiedItems", out var unidentifiedElement) && unidentifiedElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in unidentifiedElement.EnumerateArray())
                {
                    if (unidentified.Count >= MaxUnidentified) break;
                    if (element.ValueKind == JsonValueKind.String && CleanText(element.GetString()) is { Length: > 0 } text)
                    {
                        unidentified.Add(text);
                    }
                }
            }

            var mealName = root.TryGetProperty("mealName", out var mealNameElement) && mealNameElement.ValueKind == JsonValueKind.String
                ? CleanText(mealNameElement.GetString())
                : string.Empty;
            if (mealName.Length == 0)
            {
                mealName = CleanText(string.Join(", ", items.Select(i => i.Name)));
            }

            var overall = ReadNumber(root, "overallConfidence") is { } c
                ? NormalizeConfidence(c)
                : items.Count == 0 ? 0 : Math.Round(items.Average(i => i.Confidence), 2);

            var quality = ReadEnum(root, "imageQuality", FoodAnalysisPrompt.ImageQualities) ?? "unknown";
            var question = root.TryGetProperty("clarificationQuestion", out var q) && q.ValueKind == JsonValueKind.String
                ? CleanText(q.GetString(), 200)
                : string.Empty;

            return new ParsedFoodAnalysis(containsFood && items.Count > 0, mealName, items, unidentified, overall ?? 0, warnings,
                quality, question.Length == 0 ? null : question);
        }
    }

    private static ParsedFoodItem? TryParseItem(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;

        var name = ReadString(element, "name");
        if (name.Length == 0) return null;
        var englishName = ReadString(element, "englishName");
        var genericName = ReadString(element, "genericName");

        if (ReadNumber(element, "estimatedGrams") is not { } grams || grams < 1 || grams > MaxGrams) return null;

        var min = ReadNumber(element, "minGrams") ?? grams;
        var max = ReadNumber(element, "maxGrams") ?? grams;
        min = Math.Clamp(min, 1, grams);
        max = Math.Clamp(max, grams, MaxGrams);

        var uncertainty = ReadEnum(element, "portionUncertainty", new[] { "low", "medium", "high" }) ?? "medium";
        var preparation = ReadEnum(element, "preparationMethod", FoodAnalysisPrompt.PreparationMethods) ?? "unknown";
        var state = ReadEnum(element, "cookingState", FoodAnalysisPrompt.CookingStates) ?? "unknown";
        // Pisirme yontemi ile hal celisiyorsa (orn. "fried" + "raw") hal bilinmiyor kabul edilir; cig/pismis karistirilmaz.
        var cookedMethod = preparation is "boiled" or "grilled" or "fried" or "baked" or "roasted" or "steamed" or "sauteed" or "stewed";
        if ((state == "raw" && cookedMethod) || (state == "cooked" && preparation == "raw"))
        {
            state = "unknown";
        }
        else if (state == "unknown")
        {
            state = preparation == "raw" ? "raw" : cookedMethod ? "cooked" : "unknown";
        }

        var ingredients = new List<string>();
        if (element.TryGetProperty("possibleIngredients", out var ing) && ing.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in ing.EnumerateArray())
            {
                if (ingredients.Count >= MaxIngredients) break;
                if (entry.ValueKind == JsonValueKind.String && CleanText(entry.GetString(), 40) is { Length: > 0 } text
                    && !ingredients.Contains(text, StringComparer.OrdinalIgnoreCase))
                {
                    ingredients.Add(text);
                }
            }
        }

        var note = ReadString(element, "uncertainty", 160);
        if (note.Length == 0) note = ReadString(element, "note", 160);
        var hiddenFat = element.TryGetProperty("mayContainHiddenFat", out var hf) && hf.ValueKind == JsonValueKind.True;

        return new ParsedFoodItem(
            name,
            englishName.Length == 0 ? null : englishName,
            genericName.Length == 0 ? name : genericName,
            Math.Round(grams, 0),
            Math.Round(min, 0),
            Math.Round(max, 0),
            preparation,
            state,
            NormalizeConfidence(ReadNumber(element, "confidence")) ?? 0.5m,
            uncertainty,
            note.Length == 0 ? null : note,
            ingredients,
            hiddenFat,
            ReadEnum(element, "energyDensity", FoodAnalysisPrompt.EnergyDensities));
    }

    private static string ReadString(JsonElement element, string name, int maxLength = MaxNameLength) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? CleanText(value.GetString(), maxLength)
            : string.Empty;

    /// <summary>Izin verilen degerlerden biri ise kucuk harfli degeri, degilse null dondurur.</summary>
    private static string? ReadEnum(JsonElement element, string name, IReadOnlyCollection<string> allowed)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String) return null;
        var text = value.GetString()?.Trim().ToLowerInvariant();
        return text is not null && allowed.Contains(text) ? text : null;
    }

    /// <summary>Guven 0-1 araligina indirgenir; model yuzde (orn. 85) dondururse 0.85 kabul edilir.</summary>
    private static decimal? NormalizeConfidence(decimal? value) => value switch
    {
        null => null,
        < 0 => 0,
        <= 1 => Math.Round(value.Value, 2),
        <= 100 => Math.Round(value.Value / 100, 2),
        _ => 1,
    };

    private static decimal? ReadNumber(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number)) return number;
        // Bazi modeller sayiyi metin olarak dondurur ("150").
        if (value.ValueKind == JsonValueKind.String
            && decimal.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }
        return null;
    }

    /// <summary>Kontrol karakterlerini atar, bosluklari sadelestirir ve uzunlugu sinirlar.</summary>
    internal static string CleanText(string? text, int maxLength = MaxNameLength)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var builder = new StringBuilder(text.Length);
        var lastWasSpace = false;
        foreach (var ch in text.Trim())
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace && builder.Length > 0) builder.Append(' ');
                lastWasSpace = true;
                continue;
            }
            if (ch is '<' or '>') continue;
            builder.Append(ch);
            lastWasSpace = false;
        }
        var clean = builder.ToString().Trim();
        return clean.Length > maxLength ? clean[..maxLength].TrimEnd() : clean;
    }

    private static string StripCodeFence(string json)
    {
        var text = (json ?? string.Empty).Trim();
        if (!text.StartsWith("```", StringComparison.Ordinal)) return text;
        var firstNewLine = text.IndexOf('\n');
        var lastFence = text.LastIndexOf("```", StringComparison.Ordinal);
        return firstNewLine > 0 && lastFence > firstNewLine ? text[(firstNewLine + 1)..lastFence].Trim() : text;
    }
}

/// <param name="ContainsFood">Fotografta gecerli en az bir yemek tanindi mi?</param>
public sealed record ParsedFoodAnalysis(
    bool ContainsFood,
    string MealName,
    IReadOnlyList<ParsedFoodItem> Items,
    IReadOnlyList<string> UnidentifiedItems,
    decimal OverallConfidence,
    IReadOnlyList<string> Warnings,
    string ImageQuality = "unknown",
    string? ClarificationQuestion = null);

/// <summary>Dogrulanmis tek kalem. Model besin degeri vermez; yalnizca tanima ve gramaj tahmini.</summary>
public sealed record ParsedFoodItem(
    string Name,
    string? EnglishName,
    string GenericName,
    decimal EstimatedGrams,
    decimal MinGrams,
    decimal MaxGrams,
    string PreparationMethod,
    string CookingState,
    decimal Confidence,
    string PortionUncertainty,
    string? Uncertainty,
    IReadOnlyList<string> PossibleIngredients,
    bool MayContainHiddenFat,
    string? EnergyDensity);

/// <summary>Model yaniti semaya uymuyor ya da okunamiyor. Mesaj yalnizca kisa bir kod tasir, yanit icerigi tasimaz.</summary>
public sealed class FoodAnalysisInvalidResponseException : Exception
{
    public FoodAnalysisInvalidResponseException(string reason, Exception? innerException = null)
        : base($"Gecersiz goruntu analizi yaniti: {reason}", innerException)
    {
        Reason = reason;
    }

    public string Reason { get; }
}
