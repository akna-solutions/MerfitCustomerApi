using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MerfitCustomerApi.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sekiz katalog antrenmaninin kapak fotografini gunceller (veri migration'i). Yeni fotograflar Unsplash
    /// License ile ucretsizdir. Eslesme fotograf kimligine gore yapilir; admin panelinden baska gorsel secilmis
    /// antrenmanlara dokunulmaz. Tekrar calistirilabilir.
    /// </summary>
    public partial class MaleOnlyWorkoutCovers : Migration
    {
        private const string Base = "https://images.unsplash.com/";
        private const string Query = "?auto=format&fit=crop&w=1200&q=80";

        // (eski fotograf, yeni fotograf)
        private static readonly (string Old, string New)[] Covers =
        [
            ("photo-1518459031867-a89b944bffe4", "photo-1583454110551-21f2fa2afe61"), // Beginner Full Body: dambil rafi
            ("photo-1675026918756-3413844ea9e5", "photo-1541600278744-d4cba88bb2c7"), // Lower Body Strength: deadlift
            ("photo-1793393443973-1b7861e33490", "photo-1513352098199-8ccf457b35a8"), // Leg Day: barbell squat
            ("photo-1758875570127-b6ff35e42436", "photo-1758875569136-9936939e6179"), // Fat Loss HIIT: battle rope
            ("photo-1674600625236-ad76734fee0d", "photo-1714646442547-9f0b6fdadc6e"), // Home Bodyweight: evde lunge
            ("photo-1714646442330-9068099f5521", "photo-1601986313624-28c11ac26334"), // Core & Abs: asili bacak kaldirma
            ("photo-1616279967999-726904dc55cd", "photo-1648995361141-30676a75fd27"), // Cardio Blast: kosu bandi
            ("photo-1758599879178-e5be0375dee9", "photo-1531403939386-c08a16cd7eef"), // Flexibility & Mobility: oturarak esneme
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var (oldPhoto, newPhoto) in Covers)
            {
                migrationBuilder.Sql(Replace(oldPhoto, newPhoto));
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var (oldPhoto, newPhoto) in Covers)
            {
                migrationBuilder.Sql(Replace(newPhoto, oldPhoto));
            }
        }

        private static string Replace(string from, string to) => $"""
            UPDATE workout."Workout"
            SET "ImageUrl" = '{Base}{to}{Query}', "UpdatedAt" = now()
            WHERE "ImageUrl" LIKE '%/{from}%';
            """;
    }
}
