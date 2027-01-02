using MerfitCustomerApi.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using System.Reflection.Emit;

namespace MerfitCustomerApi.Infrastructure.Persistence;

/// <summary>
/// MerfitCustomerApi uygulamasinin Entity Framework Core veritabani baglamini (DbContext) temsil eder.
/// Tum entity'lere ait DbSet'leri barindirir ve MerfitCustomerApi.Infrastructure.Configurations
/// altindaki IEntityTypeConfiguration siniflarini otomatik olarak uygular.
/// </summary>
public class AppDbContext : DbContext
{
    /// <summary>
    /// AppDbContext sinifinin yeni bir ornegini, disaridan saglanan DbContext secenekleri ile olusturur.
    /// </summary>
    /// <param name="options">Baglanti dizesi ve saglayici gibi DbContext yapilandirma secenekleri.</param>
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    /// <summary>
    /// Kaydetmeden once eklenen/degisen kayitlardaki Kind=Unspecified DateTime degerlerini UTC olarak isaretler.
    /// Canli veritabanindaki bazi kolonlar (admin uygulamasindan gelen) "timestamp without time zone"; oradan
    /// okunan degerler Unspecified gelir ve Update() ile tum kolonlar yeniden yazilirken Npgsql
    /// "Cannot write DateTime with Kind=Unspecified ... only UTC is supported" hatasi verir (2027-01-02,
    /// kisisel program olusturma). Uygulama tum zamanlari UTC tuttugu icin deger degismez, yalnizca Kind duzeltilir.
    /// </summary>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        NormalizeUnspecifiedDateTimes();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    /// <inheritdoc cref="SaveChanges(bool)"/>
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        NormalizeUnspecifiedDateTimes();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void NormalizeUnspecifiedDateTimes()
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
            {
                continue;
            }

            foreach (var property in entry.Properties)
            {
                if (property.CurrentValue is DateTime { Kind: DateTimeKind.Unspecified } value)
                {
                    // DateTime esitligi Kind'a bakmadigi icin EF "ayni deger" sayip CurrentValue atamasini yok sayar;
                    // deger dogrudan nesneye yazilir (EF guncel degeri nesneden okur). Degistirilme durumu degismez.
                    var utc = DateTime.SpecifyKind(value, DateTimeKind.Utc);
                    if (property.Metadata.PropertyInfo is { CanWrite: true } clrProperty)
                    {
                        clrProperty.SetValue(entry.Entity, utc);
                    }
                    else if (property.Metadata.FieldInfo is { } field)
                    {
                        field.SetValue(entry.Entity, utc);
                    }
                }
            }
        }
    }

    /// <summary>
    /// ApplicationUser kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<ApplicationUser> ApplicationUsers => Set<ApplicationUser>();

    /// <summary>
    /// UserRefreshToken kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<UserRefreshToken> UserRefreshTokens => Set<UserRefreshToken>();

    /// <summary>
    /// E-posta dogrulama ve sifre sifirlama jetonlarina (yalnizca ozetleri) erisim saglayan DbSet.
    /// </summary>
    public DbSet<UserAccountToken> UserAccountTokens => Set<UserAccountToken>();

    /// <summary>
    /// ExternalLogin kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<ExternalLogin> ExternalLogins => Set<ExternalLogin>();

    /// <summary>
    /// UserProfile kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<UserProfile> UserProfiles => Set<UserProfile>();

    /// <summary>
    /// UserPreference kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<UserPreference> UserPreferences => Set<UserPreference>();

    /// <summary>
    /// UserNotificationSetting kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<UserNotificationSetting> UserNotificationSettings => Set<UserNotificationSetting>();

    /// <summary>
    /// UserNotificationTypeSetting kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<UserNotificationTypeSetting> UserNotificationTypeSettings => Set<UserNotificationTypeSetting>();

    /// <summary>
    /// UserPrivacySetting kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<UserPrivacySetting> UserPrivacySettings => Set<UserPrivacySetting>();

    /// <summary>
    /// UserDevice kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<UserDevice> UserDevices => Set<UserDevice>();

    /// <summary>Bildirim sablonlari.</summary>
    public DbSet<NotificationTemplate> NotificationTemplates => Set<NotificationTemplate>();

    /// <summary>Zamanlanmis bildirim kurallari.</summary>
    public DbSet<NotificationRule> NotificationRules => Set<NotificationRule>();

    /// <summary>Kural-sablon iliskileri.</summary>
    public DbSet<NotificationRuleTemplate> NotificationRuleTemplates => Set<NotificationRuleTemplate>();

    /// <summary>Admin bildirim kampanyalari.</summary>
    public DbSet<NotificationCampaign> NotificationCampaigns => Set<NotificationCampaign>();

    /// <summary>Kampanya hedef kullanicilari.</summary>
    public DbSet<NotificationCampaignUser> NotificationCampaignUsers => Set<NotificationCampaignUser>();

    /// <summary>Bildirim gonderim kuyrugu.</summary>
    public DbSet<NotificationDispatch> NotificationDispatches => Set<NotificationDispatch>();

    /// <summary>Saglayici gonderim denemeleri.</summary>
    public DbSet<NotificationDeliveryAttempt> NotificationDeliveryAttempts => Set<NotificationDeliveryAttempt>();

    /// <summary>Aylik odul bildirimi isleme kayitlari.</summary>
    public DbSet<MonthlyRewardNotificationRun> MonthlyRewardNotificationRuns => Set<MonthlyRewardNotificationRun>();

    /// <summary>
    /// Notification kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<Notification> Notifications => Set<Notification>();

    /// <summary>
    /// MuscleGroup kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<MuscleGroup> MuscleGroups => Set<MuscleGroup>();

    /// <summary>
    /// Equipment kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<Equipment> Equipments => Set<Equipment>();

    /// <summary>
    /// UserEquipment kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<UserEquipment> UserEquipments => Set<UserEquipment>();

    /// <summary>
    /// Exercise kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<Exercise> Exercises => Set<Exercise>();

    /// <summary>
    /// WorkoutCategory kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<WorkoutCategory> WorkoutCategories => Set<WorkoutCategory>();

    /// <summary>
    /// Workout kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<Workout> Workouts => Set<Workout>();

    /// <summary>
    /// WorkoutEquipment kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<WorkoutEquipment> WorkoutEquipments => Set<WorkoutEquipment>();

    /// <summary>
    /// WorkoutAttributeScore kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<WorkoutAttributeScore> WorkoutAttributeScores => Set<WorkoutAttributeScore>();

    /// <summary>Antrenman Laboratuvari test kayitlari (gercek kullanicilardan bagimsiz).</summary>
    public DbSet<WorkoutPlanSimulation> WorkoutPlanSimulations => Set<WorkoutPlanSimulation>();

    /// <summary>
    /// WorkoutExercise kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<WorkoutExercise> WorkoutExercises => Set<WorkoutExercise>();

    /// <summary>
    /// WorkoutPlan kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<WorkoutPlan> WorkoutPlans => Set<WorkoutPlan>();

    /// <summary>
    /// WorkoutPlanDay kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<WorkoutPlanDay> WorkoutPlanDays => Set<WorkoutPlanDay>();

    /// <summary>
    /// WorkoutPlanExercise kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<WorkoutPlanExercise> WorkoutPlanExercises => Set<WorkoutPlanExercise>();

    /// <summary>
    /// WorkoutSession kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<WorkoutSession> WorkoutSessions => Set<WorkoutSession>();

    /// <summary>
    /// WorkoutSessionExercise kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<WorkoutSessionExercise> WorkoutSessionExercises => Set<WorkoutSessionExercise>();

    /// <summary>
    /// WorkoutSetLog kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<WorkoutSetLog> WorkoutSetLogs => Set<WorkoutSetLog>();

    /// <summary>
    /// PersonalRecord kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<PersonalRecord> PersonalRecords => Set<PersonalRecord>();

    /// <summary>
    /// Food kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<Food> Foods => Set<Food>();

    /// <summary>
    /// Meal kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<Meal> Meals => Set<Meal>();

    /// <summary>
    /// MealItem kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<MealItem> MealItems => Set<MealItem>();

    /// <summary>
    /// NutritionGoal kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<NutritionGoal> NutritionGoals => Set<NutritionGoal>();

    /// <summary>
    /// NutritionPlan kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<NutritionPlan> NutritionPlans => Set<NutritionPlan>();

    /// <summary>
    /// NutritionPlanDay kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<NutritionPlanDay> NutritionPlanDays => Set<NutritionPlanDay>();

    /// <summary>
    /// NutritionPlanMeal kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<NutritionPlanMeal> NutritionPlanMeals => Set<NutritionPlanMeal>();

    /// <summary>
    /// NutritionPlanMealItem kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<NutritionPlanMealItem> NutritionPlanMealItems => Set<NutritionPlanMealItem>();

    /// <summary>
    /// WaterLog kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<WaterLog> WaterLogs => Set<WaterLog>();

    /// <summary>
    /// BodyMeasurement kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<BodyMeasurement> BodyMeasurements => Set<BodyMeasurement>();

    /// <summary>
    /// UserGoal kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<UserGoal> UserGoals => Set<UserGoal>();

    /// <summary>
    /// GoalHistory kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<GoalHistory> GoalHistories => Set<GoalHistory>();

    /// <summary>
    /// PersonalizationJob kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<PersonalizationJob> PersonalizationJobs => Set<PersonalizationJob>();

    /// <summary>
    /// UserStreak kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<UserStreak> UserStreaks => Set<UserStreak>();

    /// <summary>
    /// MerfitScore kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<MerfitScore> MerfitScores => Set<MerfitScore>();

    /// <summary>
    /// MiniGameSession kayitlarina erisim saglayan DbSet (mini oyun oturumlari ve odulleri).
    /// </summary>
    public DbSet<MiniGameSession> MiniGameSessions => Set<MiniGameSession>();

    /// <summary>
    /// Kullanici + gun basina adim aktivitesi (adim sayar).
    /// </summary>
    public DbSet<DailyActivity> DailyActivities => Set<DailyActivity>();

    /// <summary>
    /// Kullanicinin adim hedefi gibi aktivite ayarlari.
    /// </summary>
    public DbSet<UserActivitySetting> UserActivitySettings => Set<UserActivitySetting>();

    /// <summary>
    /// Beslenme asistani sohbetleri (kullanici ve gun basina bir sohbet).
    /// </summary>
    public DbSet<NutritionAssistantConversation> NutritionAssistantConversations => Set<NutritionAssistantConversation>();

    /// <summary>
    /// Beslenme asistani sohbet mesajlari.
    /// </summary>
    public DbSet<NutritionAssistantMessage> NutritionAssistantMessages => Set<NutritionAssistantMessage>();

    /// <summary>
    /// MerfitScoreBreakdown kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<MerfitScoreBreakdown> MerfitScoreBreakdowns => Set<MerfitScoreBreakdown>();

    /// <summary>
    /// MerfitScoreHistory kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<MerfitScoreHistory> MerfitScoreHistories => Set<MerfitScoreHistory>();

    /// <summary>
    /// Achievement kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<Achievement> Achievements => Set<Achievement>();

    /// <summary>
    /// UserAchievement kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<UserAchievement> UserAchievements => Set<UserAchievement>();

    /// <summary>
    /// LeaderboardPeriod kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<LeaderboardPeriod> LeaderboardPeriods => Set<LeaderboardPeriod>();

    /// <summary>
    /// LeaderboardEntry kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<LeaderboardEntry> LeaderboardEntries => Set<LeaderboardEntry>();

    /// <summary>
    /// Reward kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<Reward> Rewards => Set<Reward>();

    /// <summary>
    /// LeaderboardReward kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<LeaderboardReward> LeaderboardRewards => Set<LeaderboardReward>();

    /// <summary>
    /// UserReward kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<UserReward> UserRewards => Set<UserReward>();

    /// <summary>
    /// SubscriptionProduct kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<SubscriptionProduct> SubscriptionProducts => Set<SubscriptionProduct>();

    /// <summary>
    /// Subscription kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<Subscription> Subscriptions => Set<Subscription>();

    /// <summary>
    /// SubscriptionTransaction kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<SubscriptionTransaction> SubscriptionTransactions => Set<SubscriptionTransaction>();

    /// <summary>
    /// Feature kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<Feature> Features => Set<Feature>();

    /// <summary>
    /// SubscriptionPlanFeature kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<SubscriptionPlanFeature> SubscriptionPlanFeatures => Set<SubscriptionPlanFeature>();

    /// <summary>
    /// AiGenerationRequest kayitlarina erisim saglayan DbSet.
    /// </summary>
    /// <summary>Yemek fotografi analizleri (nutrition."FoodAnalysis").</summary>
    public DbSet<FoodPhotoAnalysis> FoodPhotoAnalyses => Set<FoodPhotoAnalysis>();

    /// <summary>Yemek fotografi analizi kalemleri (nutrition."FoodAnalysisItem").</summary>
    public DbSet<FoodPhotoAnalysisItem> FoodPhotoAnalysisItems => Set<FoodPhotoAnalysisItem>();

    /// <summary>Harici besin veri tabani sorgu onbellegi (nutrition."FoodNutritionCache").</summary>
    public DbSet<FoodNutritionCacheEntry> FoodNutritionCacheEntries => Set<FoodNutritionCacheEntry>();

    public DbSet<AiGenerationRequest> AiGenerationRequests => Set<AiGenerationRequest>();

    /// <summary>
    /// AiGenerationResult kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<AiGenerationResult> AiGenerationResults => Set<AiGenerationResult>();

    /// <summary>
    /// Language kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<Language> Languages => Set<Language>();

    /// <summary>
    /// Translation kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<Translation> Translations => Set<Translation>();

    /// <summary>
    /// AppContent kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<AppContent> AppContents => Set<AppContent>();

    /// <summary>
    /// FAQCategory kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<FAQCategory> FAQCategories => Set<FAQCategory>();

    /// <summary>
    /// FAQ kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<FAQ> FAQs => Set<FAQ>();

    /// <summary>
    /// SupportTicket kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<SupportTicket> SupportTickets => Set<SupportTicket>();

    /// <summary>
    /// SupportTicketMessage kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<SupportTicketMessage> SupportTicketMessages => Set<SupportTicketMessage>();

    /// <summary>
    /// LegalDocument kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<LegalDocument> LegalDocuments => Set<LegalDocument>();

    /// <summary>
    /// UserConsent kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<UserConsent> UserConsents => Set<UserConsent>();

    /// <summary>
    /// AuditLog kayitlarina erisim saglayan DbSet.
    /// </summary>
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    /// <summary>MB Shop kategorileri.</summary>
    public DbSet<StoreCategory> StoreCategories => Set<StoreCategory>();

    /// <summary>MB Shop urunleri.</summary>
    public DbSet<Product> Products => Set<Product>();

    /// <summary>Urun gorselleri.</summary>
    public DbSet<ProductImage> ProductImages => Set<ProductImage>();

    /// <summary>MB Shop kampanyalari.</summary>
    public DbSet<StoreCampaign> StoreCampaigns => Set<StoreCampaign>();

    /// <summary>Kampanya-urun iliskileri.</summary>
    public DbSet<StoreCampaignProduct> StoreCampaignProducts => Set<StoreCampaignProduct>();

    /// <summary>Kullanici sepetleri.</summary>
    public DbSet<Cart> Carts => Set<Cart>();

    /// <summary>Sepet kalemleri.</summary>
    public DbSet<CartItem> CartItems => Set<CartItem>();

    /// <summary>Teslimat adresleri.</summary>
    public DbSet<UserAddress> UserAddresses => Set<UserAddress>();

    /// <summary>Favori urunler.</summary>
    public DbSet<FavoriteProduct> FavoriteProducts => Set<FavoriteProduct>();

    /// <summary>MB Shop siparisleri.</summary>
    public DbSet<StoreOrder> StoreOrders => Set<StoreOrder>();

    /// <summary>Siparis kalemleri.</summary>
    public DbSet<StoreOrderItem> StoreOrderItems => Set<StoreOrderItem>();

    /// <summary>Siparis durum gecmisi.</summary>
    public DbSet<StoreOrderStatusHistory> StoreOrderStatusHistories => Set<StoreOrderStatusHistory>();

    /// <summary>MB Shop urun yorumlari.</summary>
    public DbSet<ProductReview> ProductReviews => Set<ProductReview>();

    /// <summary>Yorum fotograflari.</summary>
    public DbSet<ProductReviewImage> ProductReviewImages => Set<ProductReviewImage>();

    /// <summary>Yorum faydali oylari.</summary>
    public DbSet<ProductReviewVote> ProductReviewVotes => Set<ProductReviewVote>();

    /// <summary>Yorum raporlari.</summary>
    public DbSet<ProductReviewReport> ProductReviewReports => Set<ProductReviewReport>();

    /// <summary>Egzersiz - kas grubu baglantilari (yardimci kaslar).</summary>
    public DbSet<ExerciseMuscleGroup> ExerciseMuscleGroups => Set<ExerciseMuscleGroup>();

    /// <summary>Egzersiz - ekipman baglantilari.</summary>
    public DbSet<ExerciseEquipment> ExerciseEquipments => Set<ExerciseEquipment>();

    /// <summary>Antrenman motoru kullanici tercihleri.</summary>
    public DbSet<UserTrainingPreference> UserTrainingPreferences => Set<UserTrainingPreference>();

    /// <summary>Antrenman sonu kisa degerlendirmeler.</summary>
    public DbSet<WorkoutSessionFeedback> WorkoutSessionFeedbacks => Set<WorkoutSessionFeedback>();

    /// <summary>
    /// Model olustururken MerfitCustomerApi.Infrastructure.Configurations namespace'inde tanimli
    /// tum IEntityTypeConfiguration siniflarini bu assembly uzerinden otomatik olarak uygular.
    /// </summary>
    /// <param name="modelBuilder">EF Core model olusturucusu.</param>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Bu assembly icindeki (MerfitCustomerApi.Infrastructure.Configurations) tum
        // IEntityTypeConfiguration<T> siniflarini otomatik olarak model'e uygular.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // PersonalizationJob'un ayni anda birden fazla background worker instance'i tarafindan
        // (aynen ya da farkli makinelerde) iki kere islenmesini engellemek icin PostgreSQL'in
        // "xmin" sistem kolonunu optimistic concurrency token olarak kullaniyoruz: bir worker
        // Pending -> Processing gecisini kaydederken, ayni satiri okuyup ayni gecisi yapmaya
        // calisan ikinci bir worker'in SaveChanges'i DbUpdateConcurrencyException ile basarisiz
        // olur (bkz. PersonalizationJobProcessor.TryClaimJobAsync). Bu mekanizma yalnizca
        // PostgreSQL'de calisir; testlerde kullanilan Sqlite saglayicisinda atlanir (xmin sistem
        // kolonu Sqlite'ta yoktur) - testler bu senaryoyu ayrica IUnitOfWork transaction'iyla dogrular.
        if (Database.IsNpgsql())
        {
            modelBuilder.Entity<PersonalizationJob>()
                .Property<uint>("xmin")
                .HasColumnType("xid")
                .IsRowVersion();

            // Antrenman Laboratuvari kuyrugu da ayni yontemle claim edilir (bkz. WorkoutPlanSimulationProcessor).
            modelBuilder.Entity<WorkoutPlanSimulation>()
                .Property<uint>("xmin")
                .HasColumnType("xid")
                .IsRowVersion();
        }
    }
}