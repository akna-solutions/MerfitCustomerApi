using System.Collections.Concurrent;
using MerfitCustomerApi.Business.Common;
using MerfitCustomerApi.Business.Services.Nutrition;
using MerfitCustomerApi.Domain.Entities;
using MerfitCustomerApi.Domain.Entities.Enums;
using MerfitCustomerApi.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MerfitCustomerApi.Business.Services.FoodAnalysis.Nutrition;

/// <summary>
/// Taninan yiyecekler icin 100 g besin degerlerini bulur. Oncelik sirasi:
/// 1) MBFit besin katalogu (nutrition."Food"), 2) USDA FoodData Central, 3) Open Food Facts.
/// Ilk kabul edilen eslesme kullanilir; kalori ve makrolar her zaman o tek kaydin degerleridir (kaynaklar
/// birlestirilmez). Hicbir kaynakta eslesme yoksa null doner: deger uretilmez, kullanici katalogdan secer.
///
/// Harici sonuclar (bulunamayanlar dahil) bellekte ve nutrition."FoodNutritionCache" tablosunda onbelleklenir.
/// DbContext paralel kullanilmaz: onbellek tek sorguda okunur, yalnizca HTTP cagrilari paralel yapilir, yeni kayitlar
/// sonda sirayla yazilir. Dis servis hatasi ya da sure asimi "bulunamadi" olarak onbelleklenmez.
/// </summary>
public class FoodNutritionResolver
{
    /// <summary>Katalogda eslestirmeye aday olmayan, fotograf analizinde olusturulan besinlerin marka on eki.</summary>
    public const string PhotoAnalysisBrandPrefix = "Fotoğraf analizi";

    private const int CatalogCandidateLimit = 5000;

    private readonly IUnitOfWork _unitOfWork;
    private readonly IReadOnlyList<IExternalNutritionSource> _sources;
    private readonly IMemoryCache _memoryCache;
    private readonly FoodNutritionSourcesOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<FoodNutritionResolver> _logger;

    public FoodNutritionResolver(
        IUnitOfWork unitOfWork,
        IEnumerable<IExternalNutritionSource> sources,
        IMemoryCache memoryCache,
        IOptions<FoodAnalysisOptions> options,
        TimeProvider timeProvider,
        ILogger<FoodNutritionResolver> logger)
    {
        _unitOfWork = unitOfWork;
        // Sira sabittir: USDA (genel besin) once, Open Food Facts (markali urun) sonra.
        _sources = sources.OrderBy(s => s.Source == FoodNutritionSource.Usda ? 0 : 1).ToList();
        _memoryCache = memoryCache;
        _options = options.Value.NutritionSources;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Her sorgu icin eslesme ya da null (ayni sirada).</summary>
    public async Task<IReadOnlyList<NutritionMatch?>> ResolveAsync(IReadOnlyList<NutritionQuery> queries, CancellationToken cancellationToken)
    {
        var results = new NutritionMatch?[queries.Count];
        if (queries.Count == 0) return results;

        var catalog = await LoadCatalogAsync(cancellationToken);
        for (var i = 0; i < queries.Count; i++)
        {
            if (FoodCatalogMatcher.FindBestMatch(queries[i], catalog) is { } food)
            {
                results[i] = new NutritionMatch(FoodNutritionSource.Catalog, food.Name, food.FoodId, null, null,
                    food.CaloriesPer100g, food.ProteinPer100g, food.CarbsPer100g, food.FatPer100g);
            }
        }

        var pending = Enumerable.Range(0, queries.Count).Where(i => results[i] is null).ToList();
        if (pending.Count == 0) return results;

        var newEntries = new List<FoodNutritionCacheEntry>();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _options.LookupBudgetSeconds)));

        foreach (var source in _sources.Where(s => s.IsEnabled))
        {
            if (pending.Count == 0) break;
            await ResolveFromSourceAsync(source, queries, pending, results, newEntries, budget.Token, cancellationToken);
            pending = pending.Where(i => results[i] is null).ToList();
        }

        await PersistCacheAsync(newEntries);
        return results;
    }

    /// <summary>
    /// Kullanicinin sectigi besin (GET /api/foods aramasindan). Yalnizca agirlikla (g/ml) olculen ve kullanicinin
    /// gorebilecegi besinler kabul edilir: katalog, barkodla eklenen urunler ya da kullanicinin kendi kayitlari.
    /// </summary>
    public async Task<NutritionMatch?> FromFoodAsync(long userId, long foodId, CancellationToken cancellationToken)
    {
        var food = await _unitOfWork.Repository<Food>().GetQueryable()
            .Where(f => f.Id == foodId)
            .Select(f => new { f.Id, f.Name, f.Brand, f.CreatedUser, f.ServingSize, f.ServingUnit, f.Calories, f.Protein, f.Carbs, f.Fat })
            .FirstOrDefaultAsync(cancellationToken);
        if (food is null || food.ServingSize <= 0 || !ServingUnits.IsWeighable(food.ServingUnit)) return null;
        if (IsPhotoAnalysisBrand(food.Brand) && food.CreatedUser != userId) return null;

        var factor = 100m / food.ServingSize;
        return new NutritionMatch(FoodNutritionSource.Catalog, food.Name, food.Id, null, null,
            Math.Round(food.Calories * factor, 2), Math.Round(food.Protein * factor, 2),
            Math.Round(food.Carbs * factor, 2), Math.Round(food.Fat * factor, 2));
    }

    public static bool IsPhotoAnalysisBrand(string? brand) =>
        brand is not null && brand.StartsWith(PhotoAnalysisBrandPrefix, StringComparison.Ordinal);

    private async Task ResolveFromSourceAsync(
        IExternalNutritionSource source,
        IReadOnlyList<NutritionQuery> queries,
        List<int> pending,
        NutritionMatch?[] results,
        List<FoodNutritionCacheEntry> newEntries,
        CancellationToken budgetToken,
        CancellationToken requestToken)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var keys = pending.ToDictionary(i => i, i => CacheKey(queries[i], source.SearchTerms(queries[i])));
        var lookups = new List<int>();

        // 1) Bellek onbellegi.
        var dbKeys = new List<string>();
        foreach (var i in pending)
        {
            if (keys[i] is not { } key) continue;
            if (_memoryCache.TryGetValue(MemoryKey(source.Source, key), out NutritionMatch? cached))
            {
                results[i] = cached;
                continue;
            }
            dbKeys.Add(key);
            lookups.Add(i);
        }
        if (lookups.Count == 0) return;

        // 2) Veritabani onbellegi (tek sorgu).
        var distinctKeys = dbKeys.Distinct().ToList();
        var rows = await _unitOfWork.Repository<FoodNutritionCacheEntry>().GetQueryable()
            .Where(c => c.Source == source.Source && distinctKeys.Contains(c.QueryKey) && c.ExpiresAt > now)
            .ToListAsync(requestToken);
        var byKey = rows.GroupBy(r => r.QueryKey).ToDictionary(g => g.Key, g => g.First());
        var misses = new List<int>();
        foreach (var i in lookups)
        {
            if (byKey.TryGetValue(keys[i]!, out var row))
            {
                var match = ToMatch(source.Source, row);
                results[i] = match;
                Remember(source.Source, row.QueryKey, match, row.ExpiresAt);
            }
            else
            {
                misses.Add(i);
            }
        }
        if (misses.Count == 0) return;

        // 3) Dis servis (yalnizca HTTP paralel). Ayni anahtar bir kez sorgulanir.
        var found = new ConcurrentDictionary<string, NutritionMatch?>();
        using var gate = new SemaphoreSlim(Math.Max(1, _options.MaxParallelLookups));
        var tasks = misses.GroupBy(i => keys[i]!).Select(async group =>
        {
            var query = queries[group.First()];
            try
            {
                await gate.WaitAsync(budgetToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            try
            {
                found[group.Key] = await SearchAsync(source, query, budgetToken);
            }
            catch (ExternalNutritionSourceException ex)
            {
                _logger.LogWarning("Besin kaynagi kullanilamadi. Source: {Source}, Reason: {Reason}", source.Source, ex.Reason);
            }
            catch (OperationCanceledException) when (!requestToken.IsCancellationRequested)
            {
                _logger.LogWarning("Besin kaynagi arama suresi doldu. Source: {Source}", source.Source);
            }
            finally
            {
                gate.Release();
            }
        });
        await Task.WhenAll(tasks);
        requestToken.ThrowIfCancellationRequested();

        foreach (var i in misses)
        {
            var key = keys[i]!;
            if (!found.TryGetValue(key, out var match)) continue; // hata/sure asimi: onbelleklenmez
            results[i] = match;
            if (newEntries.Any(e => e.Source == source.Source && e.QueryKey == key)) continue;

            var expires = match is null
                ? now.AddHours(Math.Max(1, _options.NegativeCacheHours))
                : now.AddDays(Math.Max(1, _options.CacheDays));
            newEntries.Add(new FoodNutritionCacheEntry
            {
                Source = source.Source,
                QueryKey = key,
                Found = match is not null,
                ExternalId = match?.ExternalId,
                Name = match?.MatchedName,
                DataType = match?.DataType,
                CaloriesPer100g = match?.CaloriesPer100g,
                ProteinPer100g = match?.ProteinPer100g,
                CarbsPer100g = match?.CarbsPer100g,
                FatPer100g = match?.FatPer100g,
                ExpiresAt = expires,
                CreatedAt = now,
            });
            Remember(source.Source, key, match, expires);
        }
    }

    private static async Task<NutritionMatch?> SearchAsync(IExternalNutritionSource source, NutritionQuery query, CancellationToken cancellationToken)
    {
        foreach (var term in source.SearchTerms(query))
        {
            var candidates = await source.SearchAsync(term, cancellationToken);
            if (FoodCatalogMatcher.FindBestExternalMatch(query, term, candidates) is { } best)
            {
                return new NutritionMatch(source.Source, best.Name, null, best.ExternalId, best.DataType,
                    best.CaloriesPer100g!.Value, best.ProteinPer100g!.Value, best.CarbsPer100g!.Value, best.FatPer100g!.Value);
            }
        }
        return null;
    }

    private async Task PersistCacheAsync(List<FoodNutritionCacheEntry> entries)
    {
        if (entries.Count == 0) return;
        try
        {
            var repository = _unitOfWork.Repository<FoodNutritionCacheEntry>();
            foreach (var entry in entries)
            {
                // Suresi dolmus eski kayit varsa guncellenir (Source + QueryKey benzersizdir).
                var existing = await repository.GetQueryable(asNoTracking: false)
                    .FirstOrDefaultAsync(c => c.Source == entry.Source && c.QueryKey == entry.QueryKey, CancellationToken.None);
                if (existing is null)
                {
                    await repository.AddAsync(entry, CancellationToken.None);
                    continue;
                }
                existing.Found = entry.Found;
                existing.ExternalId = entry.ExternalId;
                existing.Name = entry.Name;
                existing.DataType = entry.DataType;
                existing.CaloriesPer100g = entry.CaloriesPer100g;
                existing.ProteinPer100g = entry.ProteinPer100g;
                existing.CarbsPer100g = entry.CarbsPer100g;
                existing.FatPer100g = entry.FatPer100g;
                existing.ExpiresAt = entry.ExpiresAt;
                existing.UpdatedAt = entry.CreatedAt;
            }
            await _unitOfWork.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            // Eszamanli ayni sorgu (benzersiz index) ya da baglanti hatasi: onbellek yazilamamasi analizi bozmaz.
            _unitOfWork.ClearTracking();
            _logger.LogWarning(ex, "Besin onbellegi yazilamadi. Entries: {Count}", entries.Count);
        }
    }

    private async Task<IReadOnlyList<CatalogFoodCandidate>> LoadCatalogAsync(CancellationToken cancellationToken)
    {
        var rows = await _unitOfWork.Repository<Food>().GetQueryable()
            .Where(f => f.Barcode == null && (f.Brand == null || !f.Brand.StartsWith(PhotoAnalysisBrandPrefix)) && f.ServingSize > 0)
            .OrderBy(f => f.Id)
            .Take(CatalogCandidateLimit)
            .Select(f => new { f.Id, f.Name, f.ServingSize, f.ServingUnit, f.Calories, f.Protein, f.Carbs, f.Fat })
            .ToListAsync(cancellationToken);

        return rows
            .Where(f => ServingUnits.IsWeighable(f.ServingUnit))
            .Select(f =>
            {
                var factor = 100m / f.ServingSize;
                return new CatalogFoodCandidate(
                    f.Id,
                    f.Name,
                    FoodCatalogMatcher.Normalize(f.Name),
                    Math.Round(f.Calories * factor, 1),
                    Math.Round(f.Protein * factor, 1),
                    Math.Round(f.Carbs * factor, 1),
                    Math.Round(f.Fat * factor, 1));
            })
            .Where(f => f.NormalizedName.Length > 0)
            .ToList();
    }

    /// <summary>Onbellek anahtari: arama metinleri + hal + yontem + enerji sinifi (secim bunlara baglidir).</summary>
    private static string? CacheKey(NutritionQuery query, IReadOnlyList<string> terms)
    {
        if (terms.Count == 0) return null;
        var key = string.Join("/", terms.Select(FoodCatalogMatcher.Normalize))
            + $"|{query.CookingState}|{query.PreparationMethod}|{query.EnergyDensity ?? "-"}";
        return key.Length > 200 ? key[..200] : key;
    }

    private static string MemoryKey(FoodNutritionSource source, string key) => $"food-nutrition:{source}:{key}";

    private void Remember(FoodNutritionSource source, string key, NutritionMatch? match, DateTime expiresAt)
    {
        var ttl = expiresAt - _timeProvider.GetUtcNow().UtcDateTime;
        if (ttl <= TimeSpan.Zero) return;
        _memoryCache.Set(MemoryKey(source, key), match, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = ttl > TimeSpan.FromHours(6) ? TimeSpan.FromHours(6) : ttl,
            Size = 1,
        });
    }

    private static NutritionMatch? ToMatch(FoodNutritionSource source, FoodNutritionCacheEntry row) =>
        row is { Found: true, CaloriesPer100g: { } kcal, ProteinPer100g: { } protein, CarbsPer100g: { } carbs, FatPer100g: { } fat }
            ? new NutritionMatch(source, row.Name ?? string.Empty, null, row.ExternalId, row.DataType, kcal, protein, carbs, fat)
            : null;
}
