using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using MerfitCustomerApi.Business.Common;
using MerfitCustomerApi.Business.Common.Pagination;
using MerfitCustomerApi.Business.Dtos.Customer.FoodAnalysis;
using MerfitCustomerApi.Business.Dtos.Customer.Nutrition;
using MerfitCustomerApi.Business.Interfaces.Services;
using MerfitCustomerApi.Business.Services.FoodAnalysis.Nutrition;
using MerfitCustomerApi.Business.Services.Nutrition;
using MerfitCustomerApi.Domain.Entities;
using MerfitCustomerApi.Domain.Entities.Enums;
using MerfitCustomerApi.Domain.Exceptions;
using MerfitCustomerApi.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MerfitCustomerApi.Business.Services.FoodAnalysis;

/// <summary>
/// IFoodAnalysisService'in varsayilan implementasyonu.
///
/// Analiz: dosya imzasi/boyutu dogrulanir -> ayni fotograf (SHA-256) son ConfirmWindowHours icinde analiz edildiyse
/// o analiz dondurulur (AI cagrisi yok, kotadan dusmez) -> gunluk kota -> fotograf goruntu modeline gonderilir ->
/// donen JSON sema ve aralik kontrollerinden gecirilir (model yalnizca tanima + gramaj verir, kalori vermez) ->
/// her yiyecek icin 100 g degerleri FoodNutritionResolver ile MBFit katalogu, USDA ve Open Food Facts'ten bulunur;
/// eslesme yoksa deger uretilmez -> analiz, kalemler, token ve tahmini maliyet nutrition."FoodAnalysis" /
/// "FoodAnalysisItem" tablolarina; kota ve yonetim listesi icin ai."AiGenerationRequest"e yazilir. Fotograf
/// saklanmaz ve loglanmaz; hicbir ogun kaydi olusmaz.
///
/// Duzenleme: kullanici ad, pisirme yontemi, gramaj, besin secimi degistirebilir; kalem ekleyip silebilir. Degisen
/// kalemlerin besin degerleri yeniden bulunur (AI cagrisi yok).
///
/// Onay: analiz kullanicinin kendi kaydi olmali, suresi gecmemis olmali. Besin degerleri istemciden degil analiz
/// kalemlerinden okunur. Kayit tek transaction icinde mevcut Meal/MealItem kurallariyla (MealLogWriter) yapilir.
/// Analizin Status alani eszamanlilik belirtecidir; ayni analiz icin ikinci istek yeni kayit olusturmaz.
/// </summary>
public class FoodAnalysisService : IFoodAnalysisService
{
    /// <summary>Onceki surumde katalogda karsiligi olmayan, model tahminiyle kaydedilen besinlerin markasi (eski kayitlar).</summary>
    public const string EstimatedFoodBrand = "Fotoğraf analizi (tahmini)";

    public const string CatalogFoodBrand = FoodNutritionResolver.PhotoAnalysisBrandPrefix + " · MBFit kataloğu";
    public const string UsdaFoodBrand = FoodNutritionResolver.PhotoAnalysisBrandPrefix + " · USDA FoodData Central";
    public const string OpenFoodFactsFoodBrand = FoodNutritionResolver.PhotoAnalysisBrandPrefix + " · Open Food Facts";

    public const string UnavailableMessage = "Fotoğraf analizi şu an kullanılamıyor. Lütfen daha sonra tekrar dene.";
    public const string BusyMessage = "Fotoğraf analizi şu an çok yoğun. Lütfen biraz sonra tekrar dene.";
    public const string TimeoutMessage = "Analiz zaman aşımına uğradı. Lütfen tekrar dene.";
    public const string InvalidResultMessage = "Analiz sonucu okunamadı. Lütfen fotoğrafı tekrar dene.";
    public const string NoFoodMessage = "Fotoğrafta tanınabilen bir yemek bulunamadı. Tabağın tamamının net göründüğü bir fotoğraf dene.";
    public const string BlurryMessage = "Fotoğraf çok bulanık ya da karanlık olduğu için yemek tanınamadı. Daha net ve aydınlık bir fotoğraf dene.";
    public const string RefusedMessage = "Bu fotoğraf analiz edilemedi. Yalnızca yemeğin göründüğü bir fotoğraf dene.";
    public const string AlreadyConfirmedMessage = "Bu analiz zaten öğüne kaydedildi.";

    private const decimal LowConfidenceThreshold = 0.6m;

    private static readonly JsonSerializerOptions StorageJson = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly IUnitOfWork _unitOfWork;
    private readonly IFoodImageAnalysisProvider _provider;
    private readonly FoodAnalysisGate _gate;
    private readonly FoodAnalysisOptions _options;
    private readonly FoodNutritionResolver _nutrition;
    private readonly MealLogWriter _mealLogWriter;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<FoodAnalysisService> _logger;

    public FoodAnalysisService(
        IUnitOfWork unitOfWork,
        IFoodImageAnalysisProvider provider,
        FoodAnalysisGate gate,
        IOptions<FoodAnalysisOptions> options,
        FoodNutritionResolver nutrition,
        IMerfitScoreService scoreService,
        TimeProvider timeProvider,
        ILogger<FoodAnalysisService> logger,
        INotificationReminderCanceller? reminderCanceller = null)
    {
        _unitOfWork = unitOfWork;
        _provider = provider;
        _gate = gate;
        _options = options.Value;
        _nutrition = nutrition;
        _mealLogWriter = new MealLogWriter(unitOfWork, scoreService, reminderCanceller);
        _timeProvider = timeProvider;
        _logger = logger;
    }

    private DateTime Now => _timeProvider.GetUtcNow().UtcDateTime;

    public async Task<FoodAnalysisStatusDto> GetStatusAsync(long userId, CancellationToken cancellationToken = default)
    {
        return new FoodAnalysisStatusDto
        {
            Enabled = _options.Enabled && _provider.IsConfigured,
            DataNotice = _options.ResolveDataNotice(),
            DailyLimit = _options.DailyAnalysisLimitPerUser,
            RemainingAnalyses = await RemainingAsync(userId, cancellationToken),
        };
    }

    public async Task<FoodAnalysisResultDto> AnalyzeAsync(long userId, FoodImageUpload upload, CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled || !_provider.IsConfigured)
        {
            throw new ExternalServiceUnavailableException(UnavailableMessage);
        }

        var image = ValidateImage(upload);
        var hash = Convert.ToHexString(SHA256.HashData(upload.Content.Span)).ToLowerInvariant();
        var now = Now;

        // Ayni fotograf (orn. ag hatasindan sonra tekrar gonderim) yeniden analiz edilmez.
        var since = now.AddHours(-Math.Max(1, _options.ConfirmWindowHours));
        var previous = await _unitOfWork.Repository<FoodPhotoAnalysis>().GetQueryable()
            .Where(a => a.UserId == userId && a.ImageSha256 == hash && a.Status != FoodPhotoAnalysisStatus.Failed && a.CreatedAt >= since)
            .OrderByDescending(a => a.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (previous is not null)
        {
            _logger.LogInformation("Ayni fotograf tekrar gonderildi; onceki analiz donuluyor. UserId: {UserId}, AnalysisId: {AnalysisId}",
                userId, previous.Id);
            var reused = await BuildResultAsync(previous, cancellationToken);
            reused.Reused = true;
            reused.RemainingAnalyses = await RemainingAsync(userId, cancellationToken);
            return reused;
        }

        var remaining = await EnsureQuotaAsync(userId, now, cancellationToken);

        var stopwatch = Stopwatch.StartNew();
        FoodImageAnalysisProviderResult result;
        try
        {
            result = await CallProviderAsync(upload.Content, image.MimeType, cancellationToken);
        }
        catch (ExternalServiceUnavailableException)
        {
            await TryRecordFailureAsync(userId, image, hash, upload.Content.Length, now, stopwatch.ElapsedMilliseconds, "provider_error", null);
            throw;
        }

        if (result.Refused)
        {
            await TryRecordFailureAsync(userId, image, hash, upload.Content.Length, now, stopwatch.ElapsedMilliseconds, "refused", result);
            throw new AppValidationException("Photo", RefusedMessage);
        }

        ParsedFoodAnalysis parsed;
        try
        {
            parsed = FoodAnalysisResponseParser.Parse(result.Json, Math.Clamp(_options.MaxItems, 1, 10));
        }
        catch (FoodAnalysisInvalidResponseException ex)
        {
            // Yanit icerigi loglanmaz; yalnizca hata kodu ve saglayici bilgisi.
            _logger.LogWarning("Fotograf analizi yaniti gecersiz. UserId: {UserId}, Provider: {Provider}, Model: {Model}, Reason: {Reason}, StopReason: {StopReason}",
                userId, result.Provider, result.Model, ex.Reason, result.StopReason);
            await TryRecordFailureAsync(userId, image, hash, upload.Content.Length, now, stopwatch.ElapsedMilliseconds, "invalid_response:" + ex.Reason, result);
            throw new ExternalServiceUnavailableException(InvalidResultMessage, ex);
        }

        var providerMs = stopwatch.ElapsedMilliseconds;
        var cost = _options.EstimateCostUsd(result.Model, result.InputTokens, result.OutputTokens);

        // Saglayici cagrisi basarili oldugu icin "yemek yok" sonucu da kotadan duser.
        var usage = NewUsageRecord(userId, image, upload.Content.Length, AiGenerationStatus.Completed, now, providerMs, result.Model);
        await _unitOfWork.Repository<AiGenerationRequest>().AddAsync(usage, cancellationToken);
        await _unitOfWork.SaveChangesAsync(CancellationToken.None);

        if (!parsed.ContainsFood)
        {
            var noFood = NewAnalysis(userId, usage.Id, image, hash, upload.Content.Length, result, cost, providerMs, now);
            noFood.Status = FoodPhotoAnalysisStatus.Failed;
            noFood.ImageQuality = parsed.ImageQuality;
            noFood.FailureReason = "no_food";
            await SaveQuietlyAsync(noFood);
            LogCompleted(userId, noFood, 0);
            throw new AppValidationException("Photo", parsed.ImageQuality is "blurry" or "dark" ? BlurryMessage : NoFoodMessage);
        }

        var matches = await _nutrition.ResolveAsync(parsed.Items.Select(ToQuery).ToList(), cancellationToken);

        var analysis = NewAnalysis(userId, usage.Id, image, hash, upload.Content.Length, result, cost, (int)stopwatch.ElapsedMilliseconds, now);
        analysis.Status = FoodPhotoAnalysisStatus.Analyzed;
        analysis.MealName = Truncate(parsed.MealName, 120);
        analysis.OverallConfidence = parsed.OverallConfidence;
        analysis.ImageQuality = parsed.ImageQuality;
        analysis.ClarificationQuestion = parsed.ClarificationQuestion;
        analysis.UnidentifiedItems = parsed.UnidentifiedItems.ToList();
        await _unitOfWork.Repository<FoodPhotoAnalysis>().AddAsync(analysis, cancellationToken);
        await _unitOfWork.SaveChangesAsync(CancellationToken.None);

        var items = parsed.Items.Select((item, index) =>
        {
            var entity = new FoodPhotoAnalysisItem
            {
                FoodAnalysisId = analysis.Id,
                Position = index + 1,
                Name = item.Name,
                EnglishName = item.EnglishName,
                GenericName = item.GenericName,
                PreparationMethod = item.PreparationMethod,
                CookingState = item.CookingState,
                EstimatedGrams = item.EstimatedGrams,
                MinGrams = item.MinGrams,
                MaxGrams = item.MaxGrams,
                Grams = item.EstimatedGrams,
                Confidence = item.Confidence,
                PortionUncertainty = item.PortionUncertainty,
                Uncertainty = item.Uncertainty,
                PossibleIngredients = item.PossibleIngredients.ToList(),
                MayContainHiddenFat = item.MayContainHiddenFat,
                EnergyDensity = item.EnergyDensity,
                CreatedAt = now,
                CreatedUser = userId,
            };
            ApplyMatch(entity, matches[index]);
            return entity;
        }).ToList();
        await _unitOfWork.Repository<FoodPhotoAnalysisItem>().AddRangeAsync(items, cancellationToken);

        // Yonetim panelindeki AI sonuc listesi icin kisa ozet (icerik/fotograf yok).
        await _unitOfWork.Repository<AiGenerationResult>().AddAsync(new AiGenerationResult
        {
            RequestId = usage.Id,
            ResultJson = JsonSerializer.Serialize(new
            {
                kind = "food_analysis",
                foodAnalysisId = analysis.Id,
                items = items.Count,
                matched = items.Count(i => i.Source != FoodNutritionSource.None),
                @in = result.InputTokens,
                @out = result.OutputTokens,
                costUsd = cost,
            }, StorageJson),
            CreatedAt = now,
            CreatedUser = userId,
        }, cancellationToken);
        await _unitOfWork.SaveChangesAsync(CancellationToken.None);

        LogCompleted(userId, analysis, items.Count);
        await TryPurgeOldResultsAsync(userId, now);

        var dto = BuildResult(analysis, items);
        dto.RemainingAnalyses = Math.Max(0, remaining - 1);
        return dto;
    }

    public async Task<FoodAnalysisResultDto> GetAsync(long userId, long analysisId, CancellationToken cancellationToken = default)
    {
        var analysis = await FindOwnedAsync(userId, analysisId, tracking: false, cancellationToken);
        var dto = await BuildResultAsync(analysis, cancellationToken);
        dto.RemainingAnalyses = await RemainingAsync(userId, cancellationToken);
        return dto;
    }

    public async Task<FoodAnalysisResultDto> UpdateItemsAsync(long userId, long analysisId, UpdateFoodAnalysisItemsRequest request, CancellationToken cancellationToken = default)
    {
        var analysis = await FindOwnedAsync(userId, analysisId, tracking: false, cancellationToken);
        EnsureEditable(analysis);

        var requested = request.Items ?? new List<UpdateFoodAnalysisItem>();
        if (requested.Count == 0)
        {
            throw new AppValidationException("Items", "En az bir yiyecek olmalıdır.");
        }
        if (requested.Count > 15)
        {
            throw new AppValidationException("Items", "En fazla 15 yiyecek olabilir.");
        }
        var ids = requested.Where(i => i.ItemId is not null).Select(i => i.ItemId!.Value).ToList();
        if (ids.Distinct().Count() != ids.Count)
        {
            throw new AppValidationException("Items", "Aynı yemek birden fazla kez gönderildi.");
        }

        var existing = await LoadItemsAsync(analysis.Id, tracking: false, cancellationToken);
        var byPosition = existing.ToDictionary(i => i.Position);

        // Her istenen kalem icin hedef durum: korunur / secilen besin / yeniden aranir.
        var plans = new List<ItemPlan>();
        foreach (var input in requested)
        {
            var name = FoodAnalysisResponseParser.CleanText(input.Name);
            if (name.Length < 2)
            {
                throw new AppValidationException("Items", "Yiyecek adı en az 2 karakter olmalıdır.");
            }
            if (input.Grams < 1 || input.Grams > FoodAnalysisResponseParser.MaxGrams)
            {
                throw new AppValidationException("Items", $"Gramaj 1 ile {FoodAnalysisResponseParser.MaxGrams:0} arasında olmalıdır.");
            }
            var englishInput = string.IsNullOrWhiteSpace(input.EnglishName) ? null : FoodAnalysisResponseParser.CleanText(input.EnglishName);
            var preparation = input.PreparationMethod?.Trim().ToLowerInvariant();
            if (preparation is not null && !FoodAnalysisPrompt.PreparationMethods.Contains(preparation))
            {
                throw new AppValidationException("Items", "Geçersiz pişirme yöntemi.");
            }

            FoodPhotoAnalysisItem? current = null;
            if (input.ItemId is { } itemId && !byPosition.TryGetValue(itemId, out current))
            {
                throw new AppValidationException("Items", "Düzenlenen yemek bu analizde bulunamadı.");
            }

            var nameChanged = current is null || !string.Equals(current.Name, name, StringComparison.Ordinal);
            var finalPreparation = preparation ?? current?.PreparationMethod ?? "unknown";
            // Ad degistiyse modelin Ingilizce adi ve enerji sinifi artik bu yiyecege ait degildir.
            var english = englishInput ?? (nameChanged ? null : current!.EnglishName);
            var state = StateFor(finalPreparation, nameChanged ? "unknown" : current!.CookingState);
            var structuralChange = nameChanged
                || !string.Equals(finalPreparation, current!.PreparationMethod, StringComparison.Ordinal)
                || !string.Equals(english, current.EnglishName, StringComparison.Ordinal);

            plans.Add(new ItemPlan(input, current, current?.Position, name, english, finalPreparation, state,
                nameChanged ? null : current!.EnergyDensity, input.FoodId, structuralChange, nameChanged,
                nameChanged ? null : current!.GenericName, current?.Source, current?.SourceFoodId));
        }

        // Kullanicinin sectigi besinler ve yeniden aranacak kalemler (AI cagrisi yok).
        var selected = new Dictionary<int, NutritionMatch>();
        foreach (var (plan, index) in plans.Select((p, i) => (p, i)).Where(x => x.p.FoodId is not null))
        {
            if (plan.CurrentFoodId == plan.FoodId && plan.CurrentSource == FoodNutritionSource.Catalog) continue;
            selected[index] = await _nutrition.FromFoodAsync(userId, plan.FoodId!.Value, cancellationToken)
                ?? throw new AppValidationException("Items", "Seçilen besin gramla kaydedilemiyor ya da bulunamadı. Başka bir besin seç.");
        }
        var toResolve = plans.Select((p, i) => (p, i))
            .Where(x => x.p.FoodId is null && x.p.StructuralChange)
            .ToList();
        var resolved = await _nutrition.ResolveAsync(
            toResolve.Select(x => new NutritionQuery(x.p.Name, null, x.p.EnglishName, x.p.PreparationMethod, x.p.CookingState, x.p.EnergyDensity)).ToList(),
            cancellationToken);
        var resolvedByIndex = toResolve.Select((x, k) => (x.i, resolved[k])).ToDictionary(x => x.i, x => x.Item2);

        // Degisiklikler tracked kayitlara uygulanir. Analiz satiri da guncellenir: Status eszamanlilik belirteci
        // oldugu icin bu arada onaylanmis bir analiz degistirilemez.
        var tracked = await FindOwnedAsync(userId, analysisId, tracking: true, cancellationToken);
        EnsureEditable(tracked);
        var trackedItems = (await LoadItemsAsync(analysisId, tracking: true, cancellationToken)).ToDictionary(i => i.Position);
        var now = Now;
        var keep = plans.Where(p => p.Position is not null).Select(p => p.Position!.Value).ToHashSet();
        var removed = trackedItems.Values.Where(i => !keep.Contains(i.Position)).ToList();
        if (removed.Count > 0)
        {
            _unitOfWork.Repository<FoodPhotoAnalysisItem>().RemoveRange(removed);
        }

        var nextPosition = existing.Count == 0 ? 1 : existing.Max(i => i.Position) + 1;
        var added = new List<FoodPhotoAnalysisItem>();
        for (var index = 0; index < plans.Count; index++)
        {
            var plan = plans[index];
            FoodPhotoAnalysisItem entity;
            if (plan.Position is null)
            {
                entity = new FoodPhotoAnalysisItem
                {
                    FoodAnalysisId = analysisId,
                    Position = nextPosition++,
                    EstimatedGrams = plan.Input.Grams,
                    MinGrams = plan.Input.Grams,
                    MaxGrams = plan.Input.Grams,
                    Confidence = 1,
                    PortionUncertainty = "low",
                    IsUserAdded = true,
                    CreatedAt = now,
                    CreatedUser = userId,
                };
                added.Add(entity);
            }
            else
            {
                entity = trackedItems[plan.Position.Value];
                entity.UpdatedAt = now;
                entity.UpdatedUser = userId;
                if (plan.StructuralChange || selected.ContainsKey(index)) entity.IsUserEdited = true;
            }

            entity.Name = plan.Name;
            entity.EnglishName = plan.EnglishName;
            entity.GenericName = plan.GenericName;
            entity.PreparationMethod = plan.PreparationMethod;
            entity.CookingState = plan.CookingState;
            entity.EnergyDensity = plan.EnergyDensity;
            entity.Grams = Math.Round(plan.Input.Grams, 0);
            if (plan.Position is not null && plan.NameChanged)
            {
                // Modelin bu yiyecege ait belirsizlik notu ve icerik tahmini artik gecerli degil.
                entity.Uncertainty = null;
                entity.PossibleIngredients = new List<string>();
                entity.MayContainHiddenFat = false;
            }

            if (selected.TryGetValue(index, out var chosen))
            {
                ApplyMatch(entity, chosen);
            }
            else if (resolvedByIndex.TryGetValue(index, out var match))
            {
                ApplyMatch(entity, match);
            }
        }
        if (added.Count > 0)
        {
            await _unitOfWork.Repository<FoodPhotoAnalysisItem>().AddRangeAsync(added, cancellationToken);
        }

        tracked.UpdatedAt = now;
        tracked.UpdatedUser = userId;
        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            _unitOfWork.ClearTracking();
            throw new ConflictException(AlreadyConfirmedMessage, "food_analysis_confirmed");
        }

        _logger.LogInformation("Fotograf analizi duzenlendi. UserId: {UserId}, AnalysisId: {AnalysisId}, Items: {Items}, Removed: {Removed}, Added: {Added}, Relookups: {Relookups}",
            userId, analysisId, plans.Count, removed.Count, added.Count, toResolve.Count + selected.Count);

        var dto = BuildResult(tracked, trackedItems.Values.Where(i => keep.Contains(i.Position)).Concat(added).ToList());
        dto.RemainingAnalyses = await RemainingAsync(userId, cancellationToken);
        return dto;
    }

    public async Task<ConfirmFoodAnalysisResponse> ConfirmAsync(long userId, long analysisId, ConfirmFoodAnalysisRequest request, CancellationToken cancellationToken = default)
    {
        var mealType = MealLogWriter.ParseMealType(request.MealType, nameof(request.MealType));
        var date = ResolveDate(request.Date);
        var now = Now;

        var analysis = await FindOwnedAsync(userId, analysisId, tracking: true, cancellationToken);
        if (analysis.Status == FoodPhotoAnalysisStatus.Confirmed)
        {
            return await AlreadyLoggedAsync(analysis, cancellationToken);
        }
        if (analysis.Status != FoodPhotoAnalysisStatus.Analyzed)
        {
            throw new AppValidationException("AnalysisId", "Başarısız bir analiz öğüne kaydedilemez.");
        }
        if (analysis.CreatedAt < now.AddHours(-Math.Max(1, _options.ConfirmWindowHours)))
        {
            throw new AppValidationException("AnalysisId", "Bu analizin süresi doldu. Lütfen fotoğrafı yeniden analiz et.");
        }

        var items = await LoadItemsAsync(analysisId, tracking: true, cancellationToken);
        if (items.Count == 0)
        {
            throw new AppValidationException("AnalysisId", "Bu analizde kaydedilecek yemek yok. Lütfen fotoğrafı yeniden analiz et.");
        }
        var selections = ResolveSelections(request.Items, items);

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        List<(MealItem Item, string Name)> logged;
        try
        {
            // Analizi "kaydedildi" olarak isaretle. Status eszamanlilik belirtecidir: ayni analiz icin eszamanli
            // ikinci onay bu satiri guncelleyemez (DbUpdateConcurrencyException) ve yeni ogun kaydi olusturmaz.
            analysis.Status = FoodPhotoAnalysisStatus.Confirmed;
            analysis.ConfirmedAt = now;
            analysis.ConfirmedMealType = mealType.ToString();
            analysis.ConfirmedDate = DateOnly.FromDateTime(date);
            analysis.UpdatedAt = now;
            analysis.UpdatedUser = userId;
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            var meal = await _mealLogWriter.GetOrCreateMealAsync(userId, date, mealType, cancellationToken);
            logged = new List<(MealItem, string)>();
            var links = new List<(FoodPhotoAnalysisItem Item, MealItem MealItem)>();
            foreach (var (item, grams) in selections)
            {
                var food = await MaterializeFoodAsync(userId, item, now, cancellationToken);
                var mealItem = await _mealLogWriter.AddItemAsync(meal, food, grams / food.ServingSize, cancellationToken);
                item.Grams = grams;
                item.UpdatedAt = now;
                links.Add((item, mealItem));
                logged.Add((mealItem, item.Name));
            }
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            foreach (var (item, mealItem) in links)
            {
                item.MealItemId = mealItem.Id;
            }
            await _unitOfWork.CommitTransactionAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await RollbackQuietlyAsync();
            var current = await FindOwnedAsync(userId, analysisId, tracking: false, cancellationToken);
            return await AlreadyLoggedAsync(current, cancellationToken);
        }
        catch
        {
            await RollbackQuietlyAsync();
            throw;
        }

        await _mealLogWriter.AfterLoggedAsync(userId, date, mealType, cancellationToken);

        _logger.LogInformation("Fotograf analizi ogune kaydedildi. UserId: {UserId}, AnalysisId: {AnalysisId}, Items: {Items}, MealType: {MealType}",
            userId, analysisId, logged.Count, mealType);

        return new ConfirmFoodAnalysisResponse
        {
            AnalysisId = analysisId,
            AlreadyLogged = false,
            Entries = logged.Select(l => ToEntry(l.Item, l.Name, mealType)).ToList(),
        };
    }

    public async Task<PagedResult<FoodAnalysisHistoryItemDto>> GetHistoryAsync(long userId, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 50);
        var now = Now;
        var since = now.AddDays(-Math.Max(1, _options.ResultRetentionDays));
        var query = _unitOfWork.Repository<FoodPhotoAnalysis>().GetQueryable()
            .Where(a => a.UserId == userId && a.Status != FoodPhotoAnalysisStatus.Failed && a.CreatedAt >= since);

        var total = await query.LongCountAsync(cancellationToken);
        var analyses = await query
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        var ids = analyses.Select(a => a.Id).ToList();
        var items = await _unitOfWork.Repository<FoodPhotoAnalysisItem>().GetQueryable()
            .Where(i => ids.Contains(i.FoodAnalysisId))
            .ToListAsync(cancellationToken);
        var byAnalysis = items.ToLookup(i => i.FoodAnalysisId);
        var confirmLimit = now.AddHours(-Math.Max(1, _options.ConfirmWindowHours));

        var rows = analyses.Select(a =>
        {
            var own = byAnalysis[a.Id].ToList();
            var counted = a.Status == FoodPhotoAnalysisStatus.Confirmed ? own.Where(i => i.MealItemId is not null).ToList() : own;
            return new FoodAnalysisHistoryItemDto
            {
                AnalysisId = a.Id,
                Status = StatusName(a.Status),
                FoodName = string.IsNullOrWhiteSpace(a.MealName) ? string.Join(", ", own.OrderBy(i => i.Position).Select(i => i.Name)) : a.MealName!,
                ItemCount = counted.Count,
                Calories = Math.Round(counted.Where(i => i.CaloriesPer100g is not null).Sum(i => i.CaloriesPer100g!.Value * i.Grams / 100m), 0),
                MealType = a.ConfirmedMealType,
                Date = a.ConfirmedDate?.ToString("yyyy-MM-dd"),
                CanConfirm = a.Status == FoodPhotoAnalysisStatus.Analyzed && a.CreatedAt >= confirmLimit,
                CreatedAt = a.CreatedAt,
            };
        }).ToList();

        return PagedResult<FoodAnalysisHistoryItemDto>.Create(rows, page, pageSize, total);
    }

    /// <summary>Duzenlenen kalemin hedef durumu. Mevcut kalemin degerleri degisiklikten once kopyalanir.</summary>
    private record ItemPlan(
        UpdateFoodAnalysisItem Input,
        FoodPhotoAnalysisItem? Current,
        int? Position,
        string Name,
        string? EnglishName,
        string PreparationMethod,
        string CookingState,
        string? EnergyDensity,
        long? FoodId,
        bool StructuralChange,
        bool NameChanged,
        string? GenericName,
        FoodNutritionSource? CurrentSource,
        long? CurrentFoodId);

    private static string StateFor(string preparationMethod, string fallback) => preparationMethod switch
    {
        "raw" => "raw",
        "boiled" or "grilled" or "fried" or "baked" or "roasted" or "steamed" or "sauteed" or "stewed" => "cooked",
        _ => fallback,
    };

    private static NutritionQuery ToQuery(ParsedFoodItem item) =>
        new(item.Name, item.GenericName, item.EnglishName, item.PreparationMethod, item.CookingState, item.EnergyDensity);

    private static void ApplyMatch(FoodPhotoAnalysisItem entity, NutritionMatch? match)
    {
        // Tek kaynak: dort deger her zaman ayni kayittan gelir ya da hepsi bos kalir.
        entity.Source = match?.Source ?? FoodNutritionSource.None;
        entity.SourceFoodId = match?.FoodId;
        entity.ExternalId = match?.ExternalId;
        entity.MatchedName = match is null ? null : Truncate(match.MatchedName, 200);
        entity.CaloriesPer100g = match?.CaloriesPer100g;
        entity.ProteinPer100g = match?.ProteinPer100g;
        entity.CarbsPer100g = match?.CarbsPer100g;
        entity.FatPer100g = match?.FatPer100g;
    }

    private void EnsureEditable(FoodPhotoAnalysis analysis)
    {
        if (analysis.Status == FoodPhotoAnalysisStatus.Confirmed)
        {
            throw new ConflictException(AlreadyConfirmedMessage, "food_analysis_confirmed");
        }
        if (analysis.Status != FoodPhotoAnalysisStatus.Analyzed)
        {
            throw new AppValidationException("AnalysisId", "Başarısız bir analiz düzenlenemez.");
        }
        if (analysis.CreatedAt < Now.AddHours(-Math.Max(1, _options.ConfirmWindowHours)))
        {
            throw new AppValidationException("AnalysisId", "Bu analizin süresi doldu. Lütfen fotoğrafı yeniden analiz et.");
        }
    }

    private async Task<FoodPhotoAnalysis> FindOwnedAsync(long userId, long analysisId, bool tracking, CancellationToken cancellationToken) =>
        await _unitOfWork.Repository<FoodPhotoAnalysis>().GetQueryable(asNoTracking: !tracking)
            .FirstOrDefaultAsync(a => a.Id == analysisId && a.UserId == userId, cancellationToken)
        // Baska kullanicinin analizi ile olmayan analiz ayni yaniti alir (varlik bilgisi sizdirilmaz).
        ?? throw new NotFoundException("Analiz bulunamadı.");

    private async Task<List<FoodPhotoAnalysisItem>> LoadItemsAsync(long analysisId, bool tracking, CancellationToken cancellationToken) =>
        await _unitOfWork.Repository<FoodPhotoAnalysisItem>().GetQueryable(asNoTracking: !tracking)
            .Where(i => i.FoodAnalysisId == analysisId)
            .OrderBy(i => i.Position)
            .ToListAsync(cancellationToken);

    private async Task<FoodAnalysisResultDto> BuildResultAsync(FoodPhotoAnalysis analysis, CancellationToken cancellationToken) =>
        BuildResult(analysis, await LoadItemsAsync(analysis.Id, tracking: false, cancellationToken));

    private FoodAnalysisResultDto BuildResult(FoodPhotoAnalysis analysis, IReadOnlyList<FoodPhotoAnalysisItem> source)
    {
        var items = source.OrderBy(i => i.Position).Select(ToItemDto).ToList();
        var priced = items.Where(i => i.Per100g is not null).ToList();

        var warnings = new List<string>();
        if (analysis.ImageQuality is "blurry" or "dark" or "partial")
        {
            warnings.Add(analysis.ImageQuality switch
            {
                "blurry" => "Fotoğraf bulanık; tanıma ve gramaj tahmini hatalı olabilir.",
                "dark" => "Fotoğraf karanlık; tanıma ve gramaj tahmini hatalı olabilir.",
                _ => "Tabağın bir kısmı görünmüyor; gramajlar eksik tahmin edilmiş olabilir.",
            });
        }
        if (items.Any(i => i.NeedsPortionConfirmation))
        {
            warnings.Add("Bazı porsiyonlar fotoğraftan net anlaşılmıyor. İşaretli gramajları kontrol et.");
        }
        var hiddenFat = items.Where(i => i.MayContainHiddenFat).Select(i => i.FoodName).ToList();
        if (hiddenFat.Count > 0)
        {
            warnings.Add($"{string.Join(", ", hiddenFat)}: kullanılan yağ, sos ya da tereyağı fotoğrafta görünmüyor; gerçek kalori daha yüksek olabilir.");
        }
        var missing = items.Where(i => i.NeedsFoodSelection).Select(i => i.FoodName).ToList();
        if (missing.Count > 0)
        {
            warnings.Add($"{string.Join(", ", missing)} için besin değeri bulunamadı. Listeden bir besin seç ya da yiyeceği çıkar.");
        }
        if (analysis.UnidentifiedItems.Count > 0)
        {
            warnings.Add($"Tanımlanamayan yiyecekler var ({string.Join(", ", analysis.UnidentifiedItems)}). Bunları ekleyebilirsin.");
        }

        var confidence = analysis.OverallConfidence ?? (items.Count == 0 ? 0 : Math.Round(items.Average(i => i.Confidence), 2));
        return new FoodAnalysisResultDto
        {
            AnalysisId = analysis.Id,
            Status = StatusName(analysis.Status),
            FoodName = string.IsNullOrWhiteSpace(analysis.MealName) ? string.Join(", ", items.Select(i => i.FoodName)) : analysis.MealName!,
            Items = items,
            Totals = new FoodAnalysisTotalsDto
            {
                Grams = priced.Sum(i => i.Grams),
                Calories = Math.Round(priced.Sum(i => i.Calories ?? 0), 0),
                Protein = Math.Round(priced.Sum(i => i.Protein ?? 0), 1),
                Carbs = Math.Round(priced.Sum(i => i.Carbs ?? 0), 1),
                Fat = Math.Round(priced.Sum(i => i.Fat ?? 0), 1),
            },
            Confidence = confidence,
            ConfidenceLevel = ConfidenceLevel(confidence),
            IsEstimate = true,
            NeedsPortionConfirmation = items.Any(i => i.NeedsPortionConfirmation),
            NeedsFoodSelection = items.Any(i => i.NeedsFoodSelection),
            ImageQuality = analysis.ImageQuality ?? "unknown",
            ClarificationQuestion = analysis.ClarificationQuestion,
            Warnings = warnings,
            UnidentifiedItems = analysis.UnidentifiedItems.ToList(),
            ConfirmBefore = analysis.CreatedAt.AddHours(Math.Max(1, _options.ConfirmWindowHours)),
            CreatedAt = analysis.CreatedAt,
        };
    }

    private static FoodAnalysisItemDto ToItemDto(FoodPhotoAnalysisItem item)
    {
        FoodAnalysisNutrientsDto? per100 = item is { CaloriesPer100g: { } kcal, ProteinPer100g: { } p, CarbsPer100g: { } c, FatPer100g: { } f }
            ? new FoodAnalysisNutrientsDto { Calories = kcal, Protein = p, Carbs = c, Fat = f }
            : null;
        var spread = item.EstimatedGrams <= 0 ? 0 : (item.MaxGrams - item.MinGrams) / item.EstimatedGrams;
        return new FoodAnalysisItemDto
        {
            ItemId = item.Position,
            FoodName = item.Name,
            EnglishName = item.EnglishName,
            PreparationMethod = item.PreparationMethod,
            CookingState = item.CookingState,
            EstimatedGrams = item.EstimatedGrams,
            MinGrams = item.MinGrams,
            MaxGrams = item.MaxGrams,
            Grams = item.Grams,
            Per100g = per100,
            Calories = per100 is null ? null : Scale(per100.Calories, item.Grams, 0),
            Protein = per100 is null ? null : Scale(per100.Protein, item.Grams, 1),
            Carbs = per100 is null ? null : Scale(per100.Carbs, item.Grams, 1),
            Fat = per100 is null ? null : Scale(per100.Fat, item.Grams, 1),
            Confidence = item.Confidence,
            ConfidenceLevel = ConfidenceLevel(item.Confidence),
            PortionUncertainty = item.PortionUncertainty,
            NeedsPortionConfirmation = !item.IsUserAdded
                && (item.PortionUncertainty == "high" || item.Confidence < LowConfidenceThreshold || spread > 0.6m),
            IsEstimate = !item.IsUserAdded,
            Uncertainty = item.Uncertainty,
            Note = item.Uncertainty,
            PossibleIngredients = item.PossibleIngredients.ToList(),
            MayContainHiddenFat = item.MayContainHiddenFat,
            NutritionSource = item.Source switch
            {
                FoodNutritionSource.Catalog => FoodAnalysisNutritionSources.Catalog,
                FoodNutritionSource.Usda => FoodAnalysisNutritionSources.Usda,
                FoodNutritionSource.OpenFoodFacts => FoodAnalysisNutritionSources.OpenFoodFacts,
                _ => FoodAnalysisNutritionSources.None,
            },
            MatchedFoodName = item.MatchedName,
            MatchedFoodId = item.SourceFoodId,
            NeedsFoodSelection = per100 is null,
            IsUserAdded = item.IsUserAdded,
        };
    }

    private static string ConfidenceLevel(decimal confidence) => confidence >= 0.8m ? "high" : confidence >= 0.55m ? "medium" : "low";

    private static string StatusName(FoodPhotoAnalysisStatus status) => status switch
    {
        FoodPhotoAnalysisStatus.Confirmed => "confirmed",
        FoodPhotoAnalysisStatus.Failed => "failed",
        _ => "analyzed",
    };

    private FoodImageInfo ValidateImage(FoodImageUpload upload)
    {
        if (upload.Content.Length == 0)
        {
            throw new AppValidationException("Photo", "Fotoğraf boş. Lütfen yeni bir fotoğraf seç.");
        }
        if (upload.Content.Length > _options.MaxImageBytes)
        {
            throw new AppValidationException("Photo", $"Fotoğraf en fazla {_options.MaxImageBytes / (1024 * 1024)} MB olabilir.");
        }

        var info = FoodImageInspector.Inspect(upload.Content.Span)
            ?? throw new AppValidationException("Photo", "Dosya bozuk ya da desteklenmeyen bir biçimde. Lütfen JPEG, PNG veya WebP fotoğraf yükle.");

        if (Math.Min(info.Width, info.Height) < _options.MinImageDimension)
        {
            throw new AppValidationException("Photo", "Fotoğraf çok küçük. Lütfen daha yüksek çözünürlüklü bir fotoğraf kullan.");
        }
        if (Math.Max(info.Width, info.Height) > _options.MaxImageDimension)
        {
            throw new AppValidationException("Photo", "Fotoğrafın çözünürlüğü çok yüksek. Lütfen fotoğrafı küçültüp tekrar dene.");
        }
        return info;
    }

    private async Task<int> RemainingAsync(long userId, CancellationToken cancellationToken)
    {
        var since = Now.AddHours(-24);
        var used = await _unitOfWork.Repository<AiGenerationRequest>().GetQueryable()
            .CountAsync(r => r.UserId == userId && r.Type == AiRequestType.FoodPhotoAnalysis
                && r.Status == AiGenerationStatus.Completed && r.CreatedAt >= since, cancellationToken);
        return Math.Max(0, _options.DailyAnalysisLimitPerUser - used);
    }

    /// <summary>Son 24 saatteki basarili analizleri sayar; kalan hakki dondurur.</summary>
    private async Task<int> EnsureQuotaAsync(long userId, DateTime now, CancellationToken cancellationToken)
    {
        var since = now.AddHours(-24);
        var recent = await _unitOfWork.Repository<AiGenerationRequest>().GetQueryable()
            .Where(r => r.UserId == userId && r.Type == AiRequestType.FoodPhotoAnalysis
                && r.Status == AiGenerationStatus.Completed && r.CreatedAt >= since)
            .Select(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

        var remaining = _options.DailyAnalysisLimitPerUser - recent.Count;
        if (remaining > 0)
        {
            return remaining;
        }

        // En eski analiz 24 saatlik pencereden ciktiginda yeni hak acilir.
        var retryAfter = recent.Count == 0 ? (TimeSpan?)null : recent.Min().AddHours(24) - now;
        throw new TooManyRequestsException("Bugünlük fotoğraf analizi hakkın doldu. Öğünü listeden arayarak ekleyebilirsin.",
            retryAfter is { } wait && wait > TimeSpan.Zero ? wait : null);
    }

    private async Task<FoodImageAnalysisProviderResult> CallProviderAsync(ReadOnlyMemory<byte> image, string mimeType, CancellationToken cancellationToken)
    {
        if (_gate.CooldownRemaining is { } cooldown)
        {
            throw new ExternalServiceUnavailableException(BusyMessage, retryAfter: cooldown);
        }
        if (!await _gate.TryEnterAsync(TimeSpan.FromSeconds(Math.Max(1, _options.QueueTimeoutSeconds)), cancellationToken))
        {
            throw new ExternalServiceUnavailableException(BusyMessage, retryAfter: TimeSpan.FromSeconds(5));
        }

        try
        {
            var request = new FoodImageAnalysisProviderRequest(image, mimeType, FoodAnalysisPrompt.Instructions, FoodAnalysisPrompt.ResponseSchema);
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    return await _provider.AnalyzeAsync(request, cancellationToken);
                }
                catch (NutritionAiProviderException ex)
                {
                    _logger.LogWarning("Fotograf analizi saglayici hatasi. Provider: {Provider}, Kind: {Kind}, Status: {Status}, ErrorCode: {ErrorCode}, Attempt: {Attempt}",
                        ex.Provider, ex.Kind, ex.StatusCode, ex.ErrorCode, attempt + 1);

                    switch (ex.Kind)
                    {
                        case NutritionAiFailureKind.Transient when attempt < Math.Max(0, _options.MaxRetries):
                            await Task.Delay(TimeSpan.FromMilliseconds(400 * (attempt + 1)), cancellationToken);
                            continue;
                        case NutritionAiFailureKind.RateLimited:
                            var wait = ex.RetryAfter ?? TimeSpan.FromSeconds(Math.Max(1, _options.DefaultCooldownSeconds));
                            _gate.StartCooldown(wait);
                            throw new ExternalServiceUnavailableException(BusyMessage, ex, wait);
                        case NutritionAiFailureKind.Timeout:
                            throw new ExternalServiceUnavailableException(TimeoutMessage, ex);
                        default:
                            throw new ExternalServiceUnavailableException(UnavailableMessage, ex, ex.RetryAfter);
                    }
                }
            }
        }
        finally
        {
            _gate.Exit();
        }
    }

    private static List<(FoodPhotoAnalysisItem Item, decimal Grams)> ResolveSelections(IReadOnlyList<ConfirmFoodAnalysisItem> requested, IReadOnlyList<FoodPhotoAnalysisItem> items)
    {
        if (requested.Count == 0)
        {
            throw new AppValidationException("Items", "En az bir yemek seçilmelidir.");
        }
        if (requested.Select(i => i.ItemId).Distinct().Count() != requested.Count)
        {
            throw new AppValidationException("Items", "Aynı yemek birden fazla kez gönderildi.");
        }

        var byId = items.ToDictionary(i => i.Position);
        return requested.Select(selection =>
        {
            if (!byId.TryGetValue(selection.ItemId, out var item))
            {
                throw new AppValidationException("Items", "Seçilen yemek bu analizde bulunamadı.");
            }
            if (selection.Grams < 1 || selection.Grams > FoodAnalysisResponseParser.MaxGrams)
            {
                throw new AppValidationException("Items", $"Gramaj 1 ile {FoodAnalysisResponseParser.MaxGrams:0} arasında olmalıdır.");
            }
            if (item.Source == FoodNutritionSource.None)
            {
                throw new AppValidationException("Items", $"\"{item.Name}\" için besin değeri bulunamadı. Listeden bir besin seç ya da yiyeceği çıkar.");
            }
            return (item, Math.Round(selection.Grams, 0));
        }).ToList();
    }

    /// <summary>
    /// Gunluk kaydi icin Food: katalog kaynakli kalemde katalogdaki besin kullanilir. Harici kaynakta (ya da katalog
    /// kaydi silinmisse) kalemin 100 g degerleriyle kullaniciya ait, aramada gorunmeyen bir Food olusturulur; ayni
    /// kullanici ayni yemegi ayni degerlerle tekrar kaydederse yeniden kullanilir.
    /// </summary>
    private async Task<Food> MaterializeFoodAsync(long userId, FoodPhotoAnalysisItem item, DateTime now, CancellationToken cancellationToken)
    {
        var foods = _unitOfWork.Repository<Food>();
        if (item.Source == FoodNutritionSource.Catalog
            && item.SourceFoodId is { } foodId
            && await foods.GetByIdAsync(foodId, cancellationToken) is { } catalogFood
            && catalogFood.ServingSize > 0
            && ServingUnits.IsWeighable(catalogFood.ServingUnit))
        {
            return catalogFood;
        }

        var brand = item.Source switch
        {
            FoodNutritionSource.Usda => UsdaFoodBrand,
            FoodNutritionSource.OpenFoodFacts => OpenFoodFactsFoodBrand,
            _ => CatalogFoodBrand,
        };
        var name = Truncate(item.Name, 200);
        var kcal = item.CaloriesPer100g!.Value;
        var protein = item.ProteinPer100g!.Value;
        var carbs = item.CarbsPer100g!.Value;
        var fat = item.FatPer100g!.Value;

        var existing = await foods.FirstOrDefaultAsync(f =>
            f.CreatedUser == userId && f.Brand == brand && f.Name == name
            && f.Calories == kcal && f.Protein == protein && f.Carbs == carbs && f.Fat == fat, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        var food = new Food
        {
            Name = name,
            Brand = brand,
            ServingSize = 100,
            ServingUnit = "g",
            Calories = kcal,
            Protein = protein,
            Carbs = carbs,
            Fat = fat,
            CreatedAt = now,
            CreatedUser = userId,
        };
        await foods.AddAsync(food, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return food;
    }

    private async Task<ConfirmFoodAnalysisResponse> AlreadyLoggedAsync(FoodPhotoAnalysis analysis, CancellationToken cancellationToken)
    {
        var response = new ConfirmFoodAnalysisResponse { AnalysisId = analysis.Id, AlreadyLogged = true };
        if (!Enum.TryParse<MealType>(analysis.ConfirmedMealType, out var mealType))
        {
            return response;
        }

        var links = await _unitOfWork.Repository<FoodPhotoAnalysisItem>().GetQueryable()
            .Where(i => i.FoodAnalysisId == analysis.Id && i.MealItemId != null)
            .OrderBy(i => i.Position)
            .Select(i => new { MealItemId = i.MealItemId!.Value, i.Name })
            .ToListAsync(cancellationToken);
        var ids = links.Select(l => l.MealItemId).ToList();
        var mealItems = await _unitOfWork.Repository<MealItem>().GetQueryable()
            .Where(i => ids.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, cancellationToken);

        // Kullanici sonradan gunlukten sildiyse o kalem donmez.
        response.Entries = links
            .Where(l => mealItems.ContainsKey(l.MealItemId))
            .Select(l => ToEntry(mealItems[l.MealItemId], l.Name, mealType))
            .ToList();
        return response;
    }

    private static CustomerMealEntryDto ToEntry(MealItem item, string name, MealType mealType) => new()
    {
        Id = item.Id,
        Type = MealLogWriter.MapMealType(mealType),
        Name = name,
        Calories = (int)Math.Round(item.Calories),
    };

    /// <summary>Kayit gunu kullanicinin saat dilimine gore dogrulanir: bugunden MaxPastDays gun once ile yarin arasi.</summary>
    private DateTime ResolveDate(DateOnly? requested)
    {
        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(_options.TimeZone);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            zone = TimeZoneInfo.Utc;
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_timeProvider.GetUtcNow(), zone).DateTime);
        var date = requested ?? today;
        if (date > today.AddDays(1) || date < today.AddDays(-Math.Max(0, _options.MaxPastDays)))
        {
            throw new AppValidationException("Date", "Bu tarihe öğün kaydedilemez.");
        }
        return date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
    }

    private FoodPhotoAnalysis NewAnalysis(long userId, long? usageId, FoodImageInfo image, string hash, int bytes,
        FoodImageAnalysisProviderResult? result, decimal? cost, long durationMs, DateTime now) => new()
    {
        UserId = userId,
        AiGenerationRequestId = usageId,
        ImageSha256 = hash,
        ImageMimeType = image.MimeType,
        ImageWidth = image.Width,
        ImageHeight = image.Height,
        ImageBytes = bytes,
        Provider = Truncate(result?.Provider ?? _provider.Name, 30),
        Model = Truncate(result?.Model ?? _provider.Model, 80),
        IsPaidTier = _options.Gemini.Paid,
        InputTokens = Math.Max(0, result?.InputTokens ?? 0),
        OutputTokens = Math.Max(0, result?.OutputTokens ?? 0),
        EstimatedCostUsd = cost,
        DurationMs = (int)Math.Min(int.MaxValue, durationMs),
        CreatedAt = now,
        CreatedUser = userId,
    };

    private static AiGenerationRequest NewUsageRecord(long userId, FoodImageInfo image, int bytes, AiGenerationStatus status, DateTime startedAt, long durationMs, string? model) => new()
    {
        UserId = userId,
        Type = AiRequestType.FoodPhotoAnalysis,
        // Fotograf ya da icerik saklanmaz; yalnizca bicim ve boyut.
        Prompt = $"Yemek fotoğrafı analizi ({image.MimeType}, {image.Width}x{image.Height}, {Math.Max(1, bytes / 1024)} KB)",
        Status = status,
        Model = model,
        StartedAt = startedAt,
        CompletedAt = startedAt.AddMilliseconds(durationMs),
        CreatedAt = startedAt,
        CreatedUser = userId,
    };

    private void LogCompleted(long userId, FoodPhotoAnalysis analysis, int items)
    {
        _logger.LogInformation(
            "Fotograf analizi tamamlandi. UserId: {UserId}, AnalysisId: {AnalysisId}, Provider: {Provider}, Model: {Model}, PaidTier: {PaidTier}, Items: {Items}, InputTokens: {InputTokens}, OutputTokens: {OutputTokens}, CostUsd: {CostUsd}, DurationMs: {DurationMs}",
            userId, analysis.Id, analysis.Provider, analysis.Model, analysis.IsPaidTier, items, analysis.InputTokens, analysis.OutputTokens,
            analysis.EstimatedCostUsd, analysis.DurationMs);
    }

    private async Task SaveQuietlyAsync(FoodPhotoAnalysis analysis)
    {
        try
        {
            await _unitOfWork.Repository<FoodPhotoAnalysis>().AddAsync(analysis, CancellationToken.None);
            await _unitOfWork.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearTracking();
            _logger.LogWarning(ex, "Fotograf analizi kaydi yazilamadi. UserId: {UserId}", analysis.UserId);
        }
    }

    private async Task TryRecordFailureAsync(long userId, FoodImageInfo image, string hash, int bytes, DateTime startedAt, long durationMs,
        string reason, FoodImageAnalysisProviderResult? result)
    {
        try
        {
            _unitOfWork.ClearTracking();
            var request = NewUsageRecord(userId, image, bytes, AiGenerationStatus.Failed, startedAt, durationMs, result?.Model ?? _provider.Model);
            await _unitOfWork.Repository<AiGenerationRequest>().AddAsync(request, CancellationToken.None);
            await _unitOfWork.SaveChangesAsync(CancellationToken.None);
            await _unitOfWork.Repository<AiGenerationResult>().AddAsync(new AiGenerationResult
            {
                RequestId = request.Id,
                ResultJson = JsonSerializer.Serialize(new { kind = "failure", reason }, StorageJson),
                CreatedAt = startedAt,
                CreatedUser = userId,
            }, CancellationToken.None);

            // Yanit alindiysa token harcanmistir: maliyet raporunda gorunsun.
            var cost = result is null ? null : _options.EstimateCostUsd(result.Model, result.InputTokens, result.OutputTokens);
            var analysis = NewAnalysis(userId, request.Id, image, hash, bytes, result, cost, durationMs, startedAt);
            analysis.Status = FoodPhotoAnalysisStatus.Failed;
            analysis.FailureReason = Truncate(reason, 100);
            await _unitOfWork.Repository<FoodPhotoAnalysis>().AddAsync(analysis, CancellationToken.None);
            await _unitOfWork.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearTracking();
            _logger.LogWarning(ex, "Fotograf analizi hata kaydi yazilamadi. UserId: {UserId}", userId);
        }
    }

    /// <summary>
    /// Saklama politikasi: ResultRetentionDays'den eski, onaylanmamis analizlerin kalemleri (yemek adlari, degerler)
    /// silinir. Analiz satiri (icerik tasimaz: model, token, maliyet) maliyet raporu icin kalir. Onaylanan kalemler
    /// gunlukteki ogun kaydina bagli oldugu icin silinmez. Fotograf zaten hic saklanmaz.
    /// </summary>
    private async Task TryPurgeOldResultsAsync(long userId, DateTime now)
    {
        try
        {
            var cutoff = now.AddDays(-Math.Max(1, _options.ResultRetentionDays));
            var oldIds = _unitOfWork.Repository<FoodPhotoAnalysis>().GetQueryable()
                .Where(a => a.UserId == userId && a.Status != FoodPhotoAnalysisStatus.Confirmed && a.CreatedAt < cutoff)
                .Select(a => a.Id);
            var stale = await _unitOfWork.Repository<FoodPhotoAnalysisItem>().GetQueryable(asNoTracking: false)
                .Where(i => oldIds.Contains(i.FoodAnalysisId))
                .Take(200)
                .ToListAsync(CancellationToken.None);
            if (stale.Count == 0) return;

            _unitOfWork.Repository<FoodPhotoAnalysisItem>().RemoveRange(stale);
            await _unitOfWork.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearTracking();
            _logger.LogWarning(ex, "Eski fotograf analizi kalemleri silinemedi. UserId: {UserId}", userId);
        }
    }

    private async Task RollbackQuietlyAsync()
    {
        try
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Fotograf analizi kayit transaction'i geri alinamadi.");
        }
        _unitOfWork.ClearTracking();
    }

    private static decimal Scale(decimal per100, decimal grams, int decimals) => Math.Round(per100 * grams / 100m, decimals);

    private static string Truncate(string? value, int max) =>
        string.IsNullOrEmpty(value) ? string.Empty : value.Length > max ? value[..max] : value;
}
