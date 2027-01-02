using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MerfitCustomerApi.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WorkoutSessionVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Idempotent: kolonlar daha once (kismen) eklenmisse migration yine de basariyla tamamlanir.
            // Mevcut (eski) oturumlar dogrulanmis kabul edilir; yeni oturumlarin degerini uygulama yazar.
            migrationBuilder.Sql("""
            ALTER TABLE workout."WorkoutSession" ADD COLUMN IF NOT EXISTS "IsVerified" boolean NOT NULL DEFAULT TRUE;
            ALTER TABLE workout."WorkoutSession" ADD COLUMN IF NOT EXISTS "VerificationIssues" character varying(200) NULL;
            """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsVerified",
                schema: "workout",
                table: "WorkoutSession");

            migrationBuilder.DropColumn(
                name: "VerificationIssues",
                schema: "workout",
                table: "WorkoutSession");
        }
    }
}
