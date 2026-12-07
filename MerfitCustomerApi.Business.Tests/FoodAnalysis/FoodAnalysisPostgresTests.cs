using MerfitCustomerApi.Business.Common;
using MerfitCustomerApi.Business.Dtos.Customer.FoodAnalysis;
using MerfitCustomerApi.Business.Interfaces.Services;
using MerfitCustomerApi.Business.Services.FoodAnalysis;
using MerfitCustomerApi.Business.Services.FoodAnalysis.Nutrition;
using MerfitCustomerApi.Business.Tests.Notifications;
using MerfitCustomerApi.Domain.Entities;
using MerfitCustomerApi.Domain.Entities.Enums;
using MerfitCustomerApi.Domain.Exceptions;
using MerfitCustomerApi.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace MerfitCustomerApi.Business.Tests.FoodAnalysis;

/// <summary>
/// Gercek PostgreSQL'de (MERFIT_TEST_POSTGRES) uctan uca: analiz -> ayni analiz icin ayni anda gelen onaylar
/// tek ogun kaydi olusturur; baska kullanicinin analizi okunamaz/duzenlenemez/kaydedilemez; onay ile eszamanli
/// duzenleme onaylanmis analizi degistiremez; tek kaynak kurali veritabaninda da uygulanir. Goruntu saglayicisi ve
/// USDA sahtedir.
/// </summary>
public class FoodAnalysisPostgresTests
{
    private static AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(Environment.GetEnvironmentVariable(PostgresNotificationQueueTests.ConnectionVariable)).Options);

    private static readonly FoodAnalysisOptions Options_ = new() { DailyAnalysisLimitPerUser = 100 };
    private static readonly FoodAnalysisGate Gate = new(Options.Create(Options_), TimeProvider.System);

    private static (FoodAnalysisService Service, AppDbContext Db) CreateService(FakeImageProvider provider)
    {
        var db = CreateContext();
        var uow = new UnitOfWork(db);
        var usda = new FakeNutritionSource(FoodNutritionSource.Usda);
        usda.Results["turkish dumplings with yogurt"] = FoodAnalysisTestData.MantiCandidates();
        // Paylasilan test veritabaninda katalog bos olabilir: pilav USDA'dan bulunur.
        usda.Results["white rice pilaf"] = new[] { new ExternalFoodCandidate("2001", "Rice, white, cooked", "SR Legacy", 130, 2.7m, 28, 0.3m) };
        var resolver = new FoodNutritionResolver(uow, new IExternalNutritionSource[] { usda }, new MemoryCache(new MemoryCacheOptions()),
            Options.Create(Options_), TimeProvider.System, NullLogger<FoodNutritionResolver>.Instance);
        var service = new FoodAnalysisService(uow, provider, Gate, Options.Create(Options_), resolver, Mock.Of<IMerfitScoreService>(),
            TimeProvider.System, NullLogger<FoodAnalysisService>.Instance);
        return (service, db);
    }

    private static async Task<long> CreateUserAsync()
    {
        await using var db = CreateContext();
        await db.Database.EnsureCreatedAsync();
        // Onceki calismalardan kalan "bulunamadi" onbellek kayitlari bu testin sahte USDA sonuclarini gizlemesin.
        await db.FoodNutritionCacheEntries.Where(c => c.Source == FoodNutritionSource.Usda).ExecuteDeleteAsync();
        var email = $"food-{Guid.NewGuid():N}@test.local";
        var user = new ApplicationUser
        {
            Email = email, NormalizedEmail = email.ToUpperInvariant(), UserName = email, NormalizedUserName = email.ToUpperInvariant(),
            PasswordHash = "x", IsActive = true, Role = UserRole.User, CreatedAt = DateTime.UtcNow,
        };
        db.ApplicationUsers.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    private static async Task<long> AnalyzeAsync(long userId)
    {
        var provider = new FakeImageProvider().Returns(FoodAnalysisTestData.ValidModelJson);
        var (service, db) = CreateService(provider);
        await using (db)
        {
            return (await service.AnalyzeAsync(userId, new FoodImageUpload(FoodAnalysisTestData.UniqueJpeg(), "image/jpeg"))).AnalysisId;
        }
    }

    private static ConfirmFoodAnalysisRequest Request() => new()
    {
        MealType = "Dinner",
        Items = { new ConfirmFoodAnalysisItem { ItemId = 1, Grams = 200 }, new ConfirmFoodAnalysisItem { ItemId = 2, Grams = 250 } },
    };

    [PostgresFact]
    public async Task ConcurrentConfirms_CreateMealItemsOnlyOnce()
    {
        var userId = await CreateUserAsync();
        var analysisId = await AnalyzeAsync(userId);
        int externalItems;
        await using (var lookup = CreateContext())
        {
            // Paylasilan test veritabaninda katalog satirlari olabilir; katalogla eslesmeyen kalemler kadar Food beklenir.
            externalItems = await lookup.FoodPhotoAnalysisItems.CountAsync(i => i.FoodAnalysisId == analysisId && i.Source != FoodNutritionSource.Catalog);
        }

        async Task<ConfirmFoodAnalysisResponse> ConfirmAsync()
        {
            var (service, db) = CreateService(new FakeImageProvider());
            await using (db)
            {
                return await service.ConfirmAsync(userId, analysisId, Request());
            }
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ConfirmAsync()));

        Assert.Single(results, r => !r.AlreadyLogged);
        var created = results.Single(r => !r.AlreadyLogged).Entries.Select(e => e.Id).OrderBy(id => id).ToList();
        Assert.All(results.Where(r => r.AlreadyLogged), r => Assert.Equal(created, r.Entries.Select(e => e.Id).OrderBy(id => id)));

        await using var check = CreateContext();
        var mealIds = await check.Meals.Where(m => m.UserId == userId).Select(m => m.Id).ToListAsync();
        Assert.Single(mealIds);
        Assert.Equal(2, await check.MealItems.CountAsync(i => mealIds.Contains(i.MealId)));
        // Kaybeden onaylardan ek besin olusmaz.
        Assert.Equal(externalItems, await check.Foods.CountAsync(f => f.CreatedUser == userId && f.Brand!.StartsWith(FoodNutritionResolver.PhotoAnalysisBrandPrefix)));
        var analysis = await check.FoodPhotoAnalyses.SingleAsync(a => a.Id == analysisId);
        Assert.Equal(FoodPhotoAnalysisStatus.Confirmed, analysis.Status);
        Assert.Equal(2, await check.FoodPhotoAnalysisItems.CountAsync(i => i.FoodAnalysisId == analysisId && i.MealItemId != null));
    }

    [PostgresFact]
    public async Task OtherUsersAnalysis_CannotBeReadEditedOrConfirmed()
    {
        var owner = await CreateUserAsync();
        var intruder = await CreateUserAsync();
        var analysisId = await AnalyzeAsync(owner);

        var (service, db) = CreateService(new FakeImageProvider());
        await using (db)
        {
            await Assert.ThrowsAsync<NotFoundException>(() => service.GetAsync(intruder, analysisId));
            await Assert.ThrowsAsync<NotFoundException>(() => service.UpdateItemsAsync(intruder, analysisId,
                new UpdateFoodAnalysisItemsRequest { Items = { new UpdateFoodAnalysisItem { ItemId = 1, Name = "Pilav", Grams = 10 } } }));
            await Assert.ThrowsAsync<NotFoundException>(() => service.ConfirmAsync(intruder, analysisId, Request()));
        }

        await using var check = CreateContext();
        Assert.False(await check.Meals.AnyAsync(m => m.UserId == intruder || m.UserId == owner));
        Assert.Equal(FoodPhotoAnalysisStatus.Analyzed, (await check.FoodPhotoAnalyses.SingleAsync(a => a.Id == analysisId)).Status);
        Assert.Equal(180m, (await check.FoodPhotoAnalysisItems.SingleAsync(i => i.FoodAnalysisId == analysisId && i.Position == 1)).Grams);
    }

    [PostgresFact]
    public async Task EditAfterConfirm_IsRejected_ByConcurrencyToken()
    {
        var userId = await CreateUserAsync();
        var analysisId = await AnalyzeAsync(userId);

        var (confirmer, db1) = CreateService(new FakeImageProvider());
        await using (db1)
        {
            await confirmer.ConfirmAsync(userId, analysisId, Request());
        }

        var (editor, db2) = CreateService(new FakeImageProvider());
        await using (db2)
        {
            await Assert.ThrowsAsync<ConflictException>(() => editor.UpdateItemsAsync(userId, analysisId,
                new UpdateFoodAnalysisItemsRequest { Items = { new UpdateFoodAnalysisItem { ItemId = 1, Name = "Pilav", Grams = 10 } } }));
        }
    }

    [PostgresFact]
    public async Task MixedOrPartialNutrition_IsRejectedByDatabase()
    {
        var userId = await CreateUserAsync();
        var analysisId = await AnalyzeAsync(userId);

        await using var db = CreateContext();
        db.FoodPhotoAnalysisItems.Add(new FoodPhotoAnalysisItem
        {
            FoodAnalysisId = analysisId, Position = 50, Name = "Bozuk", Grams = 100, Source = FoodNutritionSource.None,
            CaloriesPer100g = 100, CreatedAt = DateTime.UtcNow,
        });

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("CK_FoodAnalysisItem_Nutrition_SingleSource", ex.InnerException?.Message);
    }
}
