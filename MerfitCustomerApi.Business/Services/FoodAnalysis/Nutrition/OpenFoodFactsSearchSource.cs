using System.Globalization;
using System.Net;
using System.Text.Json;
using MerfitCustomerApi.Business.Common;
using MerfitCustomerApi.Domain.Entities.Enums;
using Microsoft.Extensions.Options;

namespace MerfitCustomerApi.Business.Services.FoodAnalysis.Nutrition;

/// <summary>
/// Open Food Facts metin aramasi (cgi/search.pl, JSON). Urun bazli (markali) bir veri tabani oldugu icin son
/// harici kaynaktir; yalnizca kendi besin tablosunda 100 g kalori, protein, karbonhidrat ve yagin hepsi olan
/// urunler aday olur. Eksik deger tahmin edilmez. OFF arama istekleri dakikada ~10 ile sinirli oldugu icin
/// sonuclar onbelleklenir (FoodNutritionResolver). BaseUrl ve User-Agent mevcut "OpenFoodFacts" bolumundendir.
/// </summary>
public sealed class OpenFoodFactsSearchSource : IExternalNutritionSource
{
    private const string Fields = "code,product_name,product_name_tr,product_name_en,generic_name,nutriments";

    private readonly HttpClient _http;
    private readonly OpenFoodFactsSearchOptions _options;

    public OpenFoodFactsSearchSource(HttpClient http, IOptions<FoodAnalysisOptions> options)
    {
        _http = http;
        _options = options.Value.NutritionSources.OpenFoodFacts;
    }

    public FoodNutritionSource Source => FoodNutritionSource.OpenFoodFacts;

    public bool IsEnabled => _options.Enabled && _http.BaseAddress is not null;

    /// <summary>Once Turkce genel ad (Turkiye urunleri), sonra Ingilizce ad.</summary>
    public IReadOnlyList<string> SearchTerms(NutritionQuery query) => new[] { query.GenericName, query.Name, query.EnglishName }
        .Where(t => !string.IsNullOrWhiteSpace(t))
        .Select(t => t!.Trim())
        .DistinctBy(FoodCatalogMatcher.Normalize)
        .Take(2)
        .ToList();

    public async Task<IReadOnlyList<ExternalFoodCandidate>> SearchAsync(string term, CancellationToken cancellationToken)
    {
        var url = $"cgi/search.pl?search_terms={Uri.EscapeDataString(term)}&search_simple=1&action=process&json=1"
            + $"&page_size={Math.Clamp(_options.PageSize, 1, 50)}&fields={Fields}";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _options.TimeoutSeconds)));
        try
        {
            using var response = await _http.GetAsync(url, timeout.Token);
            if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
            {
                throw new ExternalNutritionSourceException("OpenFoodFacts", $"http_{(int)response.StatusCode}");
            }
            if (!response.IsSuccessStatusCode) return Array.Empty<ExternalFoodCandidate>();

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
            return Parse(document.RootElement);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            throw new ExternalNutritionSourceException("OpenFoodFacts", "timeout", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new ExternalNutritionSourceException("OpenFoodFacts", "network", ex);
        }
        catch (JsonException ex)
        {
            throw new ExternalNutritionSourceException("OpenFoodFacts", "invalid_json", ex);
        }
    }

    internal static IReadOnlyList<ExternalFoodCandidate> Parse(JsonElement root)
    {
        if (!root.TryGetProperty("products", out var products) || products.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<ExternalFoodCandidate>();
        }

        var result = new List<ExternalFoodCandidate>();
        foreach (var product in products.EnumerateArray())
        {
            if (product.ValueKind != JsonValueKind.Object) continue;
            var code = ReadString(product, "code");
            var name = ReadString(product, "product_name_tr") ?? ReadString(product, "product_name")
                ?? ReadString(product, "product_name_en") ?? ReadString(product, "generic_name");
            if (code is null || name is null) continue;
            if (!product.TryGetProperty("nutriments", out var n) || n.ValueKind != JsonValueKind.Object) continue;

            result.Add(new ExternalFoodCandidate(
                code.Length > 40 ? code[..40] : code,
                name.Length > 200 ? name[..200] : name,
                "Open Food Facts",
                Round(ReadNumber(n, "energy-kcal_100g")),
                Round(ReadNumber(n, "proteins_100g")),
                Round(ReadNumber(n, "carbohydrates_100g")),
                Round(ReadNumber(n, "fat_100g"))));
        }
        return result;
    }

    private static decimal? Round(decimal? value) => value is null ? null : Math.Round(value.Value, 2);

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
        && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;

    /// <summary>Open Food Facts degerleri bazen sayi, bazen metin olarak doner.</summary>
    private static decimal? ReadNumber(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDecimal(out var number) => number,
            JsonValueKind.String when decimal.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null,
        };
    }
}
