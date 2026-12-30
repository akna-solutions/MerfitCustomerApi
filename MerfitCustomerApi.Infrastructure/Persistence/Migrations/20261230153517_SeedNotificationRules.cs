using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MerfitCustomerApi.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bildirim sablonlari ve kurallari (veri migration'i). Daha once elle calistirilmasi gereken
    /// scripts/seed_notification_templates.sql ve scripts/fix_notification_rules_rest_day_score.sql
    /// icerigini deploy'da otomatik uygular. Tekrar calistirilabilir: var olan satirlar (Name benzersiz)
    /// tekrar eklenmez, yalnizca ogun/antrenman kurallari Active yapilir.
    /// </summary>
    public partial class SeedNotificationRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1) Baslangic sablonlari ve kurallari (Paused). Var olanlara dokunulmaz.
            migrationBuilder.Sql("""
            INSERT INTO notification."NotificationTemplate" ("Name", "Type", "TitleTemplate", "BodyTemplate", "DataJson", "IsActive", "CreatedAt")
            VALUES
              ('Beslenme - öğün kaydı 1', 'NutritionReminder', 'Öğün kaydı', '{mealName} için kaydını eklemek ister misin?', '{"screen":"nutrition"}', TRUE, now()),
              ('Beslenme - öğün kaydı 2', 'NutritionReminder', 'Günün nasıl gidiyor, {firstName}?', '{mealName} kaydını eklediğinde günlük özetin güncellenir.', '{"screen":"nutrition"}', TRUE, now()),
              ('Antrenman - günün antrenmanı 1', 'WorkoutReminder', 'Bugünün antrenmanı hazır', '{workoutName} planında seni bekliyor. Uygun olduğunda başlayabilirsin.', '{"screen":"workoutPlan"}', TRUE, now()),
              ('Antrenman - günün antrenmanı 2', 'WorkoutReminder', '{firstName}, antrenman zamanı', '{workoutName} için kısa bir hatırlatma.', '{"screen":"workoutPlan"}', TRUE, now()),
              ('Motivasyon - küçük adımlar', 'DailyMotivation', 'Günaydın {firstName}', 'Küçük adımlar da ilerlemedir.', '{"screen":"dashboard"}', TRUE, now()),
              ('Motivasyon - günün hedefi', 'DailyMotivation', 'Bugün için bir hedef', 'Bir bardak su ve kısa bir yürüyüş iyi bir başlangıç olabilir.', '{"screen":"dashboard"}', TRUE, now()),
              ('Motivasyon - düzen', 'DailyMotivation', 'Devam ediyorsun', 'Düzenli olmak mükemmel olmaktan daha önemlidir.', '{"screen":"progress"}', TRUE, now()),
              ('Aylık ödül', 'Reward', 'Tebrikler {firstName}!', '{periodLabel} MB FIT Puanları sıralamasında {rank}. oldun ve {rewardTitle} kazandın.', '{"screen":"leaderboard"}', TRUE, now())
            ON CONFLICT ("Name") DO NOTHING;

            WITH rules("Name", "Description", "Kind", "LocalTime", "MealType", "Prefix") AS (
              VALUES
                ('Kahvaltı hatırlatıcısı', 'Planda kahvaltı varsa ve henüz kaydedilmediyse.', 'NutritionReminder', TIME '10:00', 'Breakfast', 'Beslenme - %'),
                ('Öğle yemeği hatırlatıcısı', 'Planda öğle yemeği varsa ve henüz kaydedilmediyse.', 'NutritionReminder', TIME '14:00', 'Lunch', 'Beslenme - %'),
                ('Akşam yemeği hatırlatıcısı', 'Planda akşam yemeği varsa ve henüz kaydedilmediyse.', 'NutritionReminder', TIME '20:30', 'Dinner', 'Beslenme - %'),
                ('Antrenman hatırlatıcısı', 'Planlı antrenman günü ve antrenman tamamlanmadıysa.', 'WorkoutReminder', TIME '18:00', NULL, 'Antrenman - %'),
                ('Günlük motivasyon', 'Her sabah kısa bir motivasyon mesajı.', 'DailyMotivation', TIME '08:30', NULL, 'Motivasyon - %')
            ), inserted AS (
              INSERT INTO notification."NotificationRule" ("Name", "Description", "Kind", "Status", "LocalTime", "DaysOfWeekMask", "MealType", "OnlyUsersWithPlan", "CreatedAt")
              SELECT r."Name", r."Description", r."Kind", 'Paused', r."LocalTime", 127, r."MealType", TRUE, now()
              FROM rules r
              WHERE NOT EXISTS (SELECT 1 FROM notification."NotificationRule" x WHERE x."Name" = r."Name")
              RETURNING "Id", "Name"
            )
            INSERT INTO notification."NotificationRuleTemplate" ("NotificationRuleId", "NotificationTemplateId", "CreatedAt")
            SELECT i."Id", t."Id", now()
            FROM inserted i
            JOIN rules r ON r."Name" = i."Name"
            JOIN notification."NotificationTemplate" t ON t."Name" LIKE r."Prefix" AND t."Type" = r."Kind"
            ON CONFLICT DO NOTHING;
            """);

            // 2) Ogun/antrenman kurallarini ac; dinlenme gunu ve puan/siralama kurallarini ekle.
            migrationBuilder.Sql("""
            UPDATE notification."NotificationRule"
            SET "Status" = 'Active', "OnlyUsersWithPlan" = FALSE, "UpdatedAt" = now()
            WHERE "Name" IN ('Kahvaltı hatırlatıcısı', 'Öğle yemeği hatırlatıcısı', 'Akşam yemeği hatırlatıcısı')
              AND ("Status" <> 'Active' OR "OnlyUsersWithPlan");

            UPDATE notification."NotificationRule"
            SET "Status" = 'Active', "UpdatedAt" = now()
            WHERE "Name" = 'Antrenman hatırlatıcısı' AND "Status" <> 'Active';

            INSERT INTO notification."NotificationTemplate" ("Name", "Type", "TitleTemplate", "BodyTemplate", "DataJson", "IsActive", "CreatedAt")
            VALUES
              ('Dinlenme günü - mini oyun 1', 'DailyMotivation', 'Bugün dinlenme günü, {firstName}', 'Dumbbell oyununu oynayarak MB FIT puanı kazanabilirsin. 🏋️', '{"screen":"dashboard"}', TRUE, now()),
              ('Dinlenme günü - mini oyun 2', 'DailyMotivation', 'Dinlenirken puan topla', 'Kısa bir dumbbell oyunu oyna, sıralamada yüksel!', '{"screen":"dashboard"}', TRUE, now()),
              ('Puan - sıralama 1', 'LeaderboardUpdate', 'MB FIT puanın: {score}', '{firstName}, bu ay {totalUsers} kişi arasında {rank}. sıradasın. Ha gayret! 💪', '{"screen":"leaderboard"}', TRUE, now()),
              ('Puan - sıralama 2', 'LeaderboardUpdate', 'Sıralamada {rank}. sıradasın', 'Bu ayki MB FIT puanın {score}. Bir antrenman daha, bir basamak yukarı! Ha gayret!', '{"screen":"leaderboard"}', TRUE, now())
            ON CONFLICT ("Name") DO NOTHING;

            -- DaysOfWeekMask: bit (1 << DayOfWeek), Pazar=0. Pzt(2) + Car(8) + Cum(32) = 42.
            WITH rules("Name", "Description", "Kind", "LocalTime", "Mask", "Prefix") AS (
              VALUES
                ('Dinlenme günü mini oyun', 'Antrenman planında bugün antrenman yoksa ve mini oyunu oynamadıysa.', 'RestDayReminder', TIME '12:00', 127, 'Dinlenme günü - %'),
                ('MB FIT puan ve sıralama', 'Haftada 3 gün bu ayki puan ve sıra (puanı olan kullanıcılar).', 'ScoreUpdate', TIME '19:00', 42, 'Puan - sıralama %')
            ), inserted AS (
              INSERT INTO notification."NotificationRule" ("Name", "Description", "Kind", "Status", "LocalTime", "DaysOfWeekMask", "MealType", "OnlyUsersWithPlan", "CreatedAt")
              SELECT r."Name", r."Description", r."Kind", 'Active', r."LocalTime", r."Mask", NULL, TRUE, now()
              FROM rules r
              WHERE NOT EXISTS (SELECT 1 FROM notification."NotificationRule" x WHERE x."Name" = r."Name")
              RETURNING "Id", "Name"
            )
            INSERT INTO notification."NotificationRuleTemplate" ("NotificationRuleId", "NotificationTemplateId", "CreatedAt")
            SELECT i."Id", t."Id", now()
            FROM inserted i
            JOIN rules r ON r."Name" = i."Name"
            JOIN notification."NotificationTemplate" t ON t."Name" LIKE r."Prefix"
            ON CONFLICT DO NOTHING;
            """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Veri migration'i: kullanicilara gonderilmis bildirimler bu kural/sablonlara bagli olabilecegi
            // icin geri alirken satirlar silinmez.
        }
    }
}
