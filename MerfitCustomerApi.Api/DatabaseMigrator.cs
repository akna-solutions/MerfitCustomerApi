using MerfitCustomerApi.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MerfitCustomerApi.Api;

/// <summary>
/// Uygulama acilisinda bekleyen EF Core migration'larini uygular; boylece sema/veri degisiklikleri
/// deploy ile gelir ve veritabaninda elle SQL calistirmak gerekmez.
/// Kapatmak icin: Database__MigrateOnStartup=false.
///
/// Sonuc <see cref="Status"/> icinde tutulur ve GET /api/system/migrations ile okunur; boylece bir migration
/// canlida uygulanamadiginda sunucu loglarina girmeden hangi migration'in ve neden takildigi gorulebilir.
/// </summary>
public static class DatabaseMigrator
{
    public static MigrationStatus Status { get; private set; } = new("not-run", 0, [], [], null, null, null);

    private static IReadOnlyList<string> Reconciled = [];

    public static void ApplyPendingMigrations(WebApplication app)
    {
        if (!app.Configuration.GetValue("Database:MigrateOnStartup", true))
        {
            app.Logger.LogInformation("Database:MigrateOnStartup=false; acilista migration uygulanmadi.");
            Status = Status with { State = "disabled", CheckedAt = DateTime.UtcNow };
            return;
        }

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        try
        {
            // BaselineExistingSchema bos oldugu icin migration gecmisi olmayan bir veritabaninda zincir
            // calistirilamaz; boyle bir veritabanina dokunulmaz.
            if (!db.Database.GetAppliedMigrations().Any())
            {
                app.Logger.LogWarning("__EFMigrationsHistory bos veya yok; acilista migration uygulanmadi.");
                Status = Snapshot(db, "skipped-empty-history", null);
                return;
            }

            var reconciled = LegacyMigrationReconciler.Reconcile(db);
            Reconciled = reconciled;
            if (reconciled.Count > 0)
            {
                app.Logger.LogWarning(
                    "Semasi veritabaninda zaten bulunan ama gecmise yazilmamis migration'lar gecmise eklendi: {Migrations}",
                    string.Join(", ", reconciled));
            }

            var pending = db.Database.GetPendingMigrations().ToList();
            if (pending.Count == 0)
            {
                Status = Snapshot(db, "up-to-date", null);
                return;
            }

            app.Logger.LogInformation("Bekleyen migration'lar uygulaniyor: {Migrations}", string.Join(", ", pending));
            db.Database.Migrate();
            app.Logger.LogInformation("Migration'lar uygulandi.");
            Status = Snapshot(db, "applied", null);
        }
        catch (Exception ex)
        {
            // Uygulama acilisi bozulmaz; hata loglanir ve bir sonraki deploy/yeniden baslatmada tekrar denenir.
            app.Logger.LogError(ex, "Acilista migration uygulanamadi.");
            Status = Snapshot(db, "failed", ex);
        }
    }

    private static MigrationStatus Snapshot(AppDbContext db, string state, Exception? error)
    {
        int applied = 0;
        IReadOnlyList<string> pending = [];
        try
        {
            applied = db.Database.GetAppliedMigrations().Count();
            pending = db.Database.GetPendingMigrations().ToList();
        }
        catch
        {
            // Durum okunamazsa yalnizca hata bilgisi doner.
        }

        string? failedMigration = error is null ? null : pending.FirstOrDefault();
        return new MigrationStatus(state, applied, pending, Reconciled, failedMigration, Describe(error), DateTime.UtcNow);
    }

    private static string? Describe(Exception? error)
    {
        if (error is null)
        {
            return null;
        }

        var postgres = error as PostgresException ?? error.InnerException as PostgresException;
        var text = postgres is not null
            ? $"{postgres.SqlState}: {postgres.MessageText}"
            : $"{error.GetType().Name}: {error.Message}";
        return text.Length > 300 ? text[..300] : text;
    }
}

/// <summary>Acilistaki migration calismasinin sonucu (GET /api/system/migrations).</summary>
public sealed record MigrationStatus(
    string State,
    int AppliedCount,
    IReadOnlyList<string> Pending,
    IReadOnlyList<string> Reconciled,
    string? FailedMigration,
    string? Error,
    DateTime? CheckedAt);
