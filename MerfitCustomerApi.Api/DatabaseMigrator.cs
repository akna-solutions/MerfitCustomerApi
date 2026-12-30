using MerfitCustomerApi.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MerfitCustomerApi.Api;

/// <summary>
/// Uygulama acilisinda bekleyen EF Core migration'larini uygular; boylece sema/veri degisiklikleri
/// deploy ile gelir ve veritabaninda elle SQL calistirmak gerekmez.
/// Kapatmak icin: Database__MigrateOnStartup=false.
/// </summary>
public static class DatabaseMigrator
{
    public static void ApplyPendingMigrations(WebApplication app)
    {
        if (!app.Configuration.GetValue("Database:MigrateOnStartup", true))
        {
            app.Logger.LogInformation("Database:MigrateOnStartup=false; acilista migration uygulanmadi.");
            return;
        }

        try
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            // BaselineExistingSchema bos oldugu icin migration gecmisi olmayan bir veritabaninda zincir
            // calistirilamaz; boyle bir veritabanina dokunulmaz.
            if (!db.Database.GetAppliedMigrations().Any())
            {
                app.Logger.LogWarning("__EFMigrationsHistory bos veya yok; acilista migration uygulanmadi.");
                return;
            }

            var pending = db.Database.GetPendingMigrations().ToList();
            if (pending.Count == 0)
            {
                return;
            }

            app.Logger.LogInformation("Bekleyen migration'lar uygulaniyor: {Migrations}", string.Join(", ", pending));
            db.Database.Migrate();
            app.Logger.LogInformation("Migration'lar uygulandi.");
        }
        catch (Exception ex)
        {
            // Uygulama acilisi bozulmaz; hata loglanir ve bir sonraki deploy/yeniden baslatmada tekrar denenir.
            app.Logger.LogError(ex, "Acilista migration uygulanamadi.");
        }
    }
}
