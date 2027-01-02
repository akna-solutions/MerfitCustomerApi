using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MerfitCustomerApi.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Uc katalog antrenmaninin kapak fotografini gunceller (veri migration'i). Yeni fotograflar Unsplash
    /// License ile ucretsizdir. Eslesme fotograf kimligine gore yapilir; admin panelinden baska gorsel secilmis
    /// antrenmanlara dokunulmaz. Tekrar calistirilabilir.
    /// </summary>
    public partial class UpdateWorkoutCoverPhotos : Migration
    {
        private const string Base = "https://images.unsplash.com/";
        private const string Query = "?auto=format&fit=crop&w=1200&q=80";

        private static readonly (string Old, string New)[] Covers =
        [
            ("photo-1601986313624-28c11ac26334", "photo-1594737625785-a6cbdabd333c"), // Core & Abs: dambille plank / sinav
            ("photo-1648995361141-30676a75fd27", "photo-1738524107393-3b001d7af606"), // Cardio Blast: kosu bandi
            ("photo-1745329532611-03818982ed31", "photo-1641337221253-fdc7237f6b61"), // Pull Day: dambil curl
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
