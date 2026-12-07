using System.Globalization;
using System.Net;
using System.Text.Json;
using MerfitCustomerApi.Business.Common;
using MerfitCustomerApi.Domain.Entities.Enums;
using Microsoft.Extensions.Options;

namespace MerfitCustomerApi.Business.Services.FoodAnalysis.Nutrition;

/// <summary>
/// USDA FoodData Central arama istemcisi (GET /foods/search). Yalnizca markasiz genel veri turleri aranir
/// (Foundation, SR Legacy, Survey (FNDDS)); arama sonucundaki besin degerleri bu turlerde 100 g icindir.
/// Anahtar yalnizca X-Api-Key basliginda gider, loglanmaz. Veri CC0 (kamu malı); kaynak olarak "USDA FoodData Central"
/// gosterilir.
/// </summary>
public sealed class UsdaFoodDataCentralSource : IExternalNutritionSource
{
    // FoodData Central besin kimlikleri.
    private const int EnergyKcal = 1008;
    private const int EnergyAtwaterGeneral = 2047;
    private const int EnergyAtwaterSpecific = 2048;
    private const int Protein = 1003;
    private const int Fat = 1004;
    private const int CarbsByDifference = 1005;
    private const int CarbsBySummation = 1050;

    private readonly HttpClient _http;
    private readonly UsdaFoodDataCentralOptions _options;
    private readonly string? _apiKey;

    public UsdaFoodDataCentralSource(HttpClient http, IOptions<FoodAnalysisOptions> options)
    {
        _http = http;
        _options = options.Value.NutritionSources.Usda;
        _apiKey = _options.ResolveApiKey();
    }

    public FoodNutritionSource Source => FoodNutritionSource.Usda;

    public bool IsEnabled => _options.Enabled && _apiKey is not null && _http.BaseAddress is not null;

    /// <summary>Ingilizce ad (ve varsa pisirme yontemi) ile aranir; Ingilizce ad yoksa USDA atlanir.</summary>
    public IReadOnlyList<string> SearchTerms(NutritionQuery query)
    {
        if (string.IsNullOrWhiteSpace(query.EnglishName)) return Array.Empty<string>();
        var name = query.EnglishName.Trim();
        var normalized = FoodCatalogMatcher.Normalize(name);
        var word = query.PreparationMethod switch
        {
            "boiled" => "boiled",
            "grilled" => "grilled",
            "fried" => "fried",
            "baked" => "baked",
            "roasted" => "roasted",
            "steamed" => "steamed",
            "stewed" => "stewed",
            "raw" => "raw",
            _ => query.CookingState == "raw" ? "raw" : null,
        };
        return word is not null && !normalized.Split(' ').Contains(word) ? new[] { $"{name} {word}", name } : new[] { name };
    }

    public async Task<IReadOnlyList<ExternalFoodCandidate>> SearchAsync(string term, CancellationToken cancellationToken)
    {
        var dataTypes = string.Join("&", (_options.DataTypes ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => "dataType=" + Uri.EscapeDataString(t)));
        var url = $"foods/search?query={Uri.EscapeDataString(term)}&pageSize={Math.Clamp(_options.PageSize, 1, 50)}"
            + (dataTypes.Length > 0 ? "&" + dataTypes : string.Empty);

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("X-Api-Key", _apiKey);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _options.TimeoutSeconds)));
        try
        {
            using var response = await _http.SendAsync(request, timeout.Token);
            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized
                || (int)response.StatusCode >= 500)
            {
                throw new ExternalNutritionSourceException("USDA", $"http_{(int)response.StatusCode}");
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
            throw new ExternalNutritionSourceException("USDA", "timeout", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new ExternalNutritionSourceException("USDA", "network", ex);
        }
        catch (JsonException ex)
        {
            throw new ExternalNutritionSourceException("USDA", "invalid_json", ex);
        }
    }

    internal static IReadOnlyList<ExternalFoodCandidate> Parse(JsonElement root)
    {
        if (!root.TryGetProperty("foods", out var foods) || foods.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<ExternalFoodCandidate>();
        }

        var result = new List<ExternalFoodCandidate>();
        foreach (var food in foods.EnumerateArray())
        {
            if (food.ValueKind != JsonValueKind.Object) continue;
            var id = food.TryGetProperty("fdcId", out var idElement) && idElement.TryGetInt64(out var fdcId) ? fdcId : 0;
            var name = food.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
            if (id <= 0 || string.IsNullOrWhiteSpace(name)) continue;
            var dataType = food.TryGetProperty("dataType", out var dt) && dt.ValueKind == JsonValueKind.String ? dt.GetString() : null;

            var nutrients = new Dictionary<int, decimal>();
            if (food.TryGetProperty("foodNutrients", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var n in list.EnumerateArray())
                {
                    if (!n.TryGetProperty("nutrientId", out var nid) || !nid.TryGetInt32(out var nutrientId)) continue;
                    if (!n.TryGetProperty("value", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetDecimal(out var value)) continue;
                    // Enerji degerleri yalnizca kcal biriminde kabul edilir (kJ kayitlari atlanir).
                    if (nutrientId is EnergyKcal or EnergyAtwaterGeneral or EnergyAtwaterSpecific
                        && n.TryGetProperty("unitName", out var unit) && unit.ValueKind == JsonValueKind.String
                        && !string.Equals(unit.GetString(), "KCAL", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    nutrients.TryAdd(nutrientId, value);
                }
            }

            decimal? Pick(params int[] ids)
            {
                foreach (var nutrientId in ids)
                {
                    if (nutrients.TryGetValue(nutrientId, out var value)) return Math.Round(value, 2);
                }
                return null;
            }

            result.Add(new ExternalFoodCandidate(
                id.ToString(CultureInfo.InvariantCulture),
                name.Trim(),
                dataType,
                Pick(EnergyKcal, EnergyAtwaterSpecific, EnergyAtwaterGeneral),
                Pick(Protein),
                Pick(CarbsByDifference, CarbsBySummation),
                Pick(Fat)));
        }
        return result;
    }
}
