using MerfitCustomerApi.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MerfitCustomerApi.Api;

/// <summary>
/// Canli veritabaninda eski migration'larin bir kismi elle SQL ile uygulanmis ama __EFMigrationsHistory'ye
/// yazilmamis (2027-01-02'de 11 kayit vardi). Bu durumda Migrate() ilk eksik migration'da "relation already
/// exists" hatasiyla durur ve sonraki hicbir migration uygulanmaz.
///
/// Bu sinif, asagidaki eski migration'lar icin o migration'in olusturdugu son nesneye (tablo, kolon veya index)
/// bakar: nesne veritabaninda varsa migration uygulanmis sayilir ve gecmise eklenir. Nesne yoksa dokunulmaz;
/// Migrate() onu normal sekilde uygular. Yalnizca elle uygulanmis olabilecek eski sema migration'lari listededir;
/// veri migration'lari (SeedNotificationRules ve sonrasi) idempotent oldugu icin her zaman Migrate() ile calisir.
/// </summary>
public static class LegacyMigrationReconciler
{
    private const string ProductVersion = "9.0.19";

    /// <summary>MigrationId -> migration uygulanmissa true donen SQL (tek boolean sutun).</summary>
    private static readonly (string MigrationId, string AppliedCheckSql)[] LegacyMigrations =
    [
        ("20261010142524_BaselineExistingSchema", "SELECT TRUE"), // bos migration: mevcut semayi temsil eder
        ("20261010142602_AddWorkoutAttributeScores", Index("workout", "IX_WorkoutAttributeScore_WorkoutId_AttributeType")),
        ("20261012065545_AddUserNotificationTypeSetting", Index("profile", "IX_UserNotificationTypeSetting_UserId_Type")),
        ("20261012071845_AddPreferredTrainingDays", Column("profile", "UserProfile", "PreferredTrainingDays")),
        ("20261012102919_AddPersonalizedNutritionPlan", Column("profile", "UserProfile", "ExcludedFoodIds")),
        ("20261012135026_AddNotificationEngine", Index("notification", "IX_NotificationTemplate_Name")),
        ("20261013082020_AddMiniGameSessions", Index("gamification", "IX_MiniGameSession_UserId_StartedAt")),
        ("20261013094317_AddNutritionAssistant", Index("ai", "UX_NutritionAssistantConversation_UserId_Date")),
        ("20261013145418_AddUserAccountTokens", Table("authentication", "UserAccountToken")),
        ("20261013153033_AccountCodeAttempts", Column("authentication", "UserAccountToken", "AttemptCount")),
        ("20261014134902_ExternalLoginUniqueProvider", Index("authentication", "IX_ExternalLogin_Provider_ProviderUserId")),
        ("20261126082157_PerformanceIndexes", Index("profile", "IX_BodyMeasurement_UserId_RecordedAt")),
        ("20261207091734_FoodPhotoAnalysis", Index("nutrition", "IX_FoodNutritionCache_Source_QueryKey")),
    ];

    /// <summary>Gecmise eklenen migration'lari doner.</summary>
    public static IReadOnlyList<string> Reconcile(AppDbContext db)
    {
        var applied = db.Database.GetAppliedMigrations().ToHashSet();
        var known = db.Database.GetMigrations().ToHashSet();
        var added = new List<string>();

        foreach (var (migrationId, checkSql) in LegacyMigrations)
        {
            if (applied.Contains(migrationId) || !known.Contains(migrationId))
            {
                continue;
            }

            if (!db.Database.SqlQueryRaw<bool>($"SELECT ({checkSql}) AS \"Value\"").AsEnumerable().First())
            {
                continue;
            }

            db.Database.ExecuteSqlRaw(
                "INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ({0}, {1}) ON CONFLICT DO NOTHING",
                migrationId, ProductVersion);
            added.Add(migrationId);
        }

        return added;
    }

    private static string Table(string schema, string table) =>
        $"to_regclass('{schema}.\"{table}\"') IS NOT NULL";

    private static string Index(string schema, string index) =>
        $"to_regclass('{schema}.\"{index}\"') IS NOT NULL";

    private static string Column(string schema, string table, string column) =>
        $"EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = '{schema}' AND table_name = '{table}' AND column_name = '{column}')";
}
