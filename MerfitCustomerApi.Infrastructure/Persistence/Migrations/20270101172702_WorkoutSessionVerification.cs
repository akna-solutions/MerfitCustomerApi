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
            migrationBuilder.AddColumn<bool>(
                name: "IsVerified",
                schema: "workout",
                table: "WorkoutSession",
                type: "boolean",
                nullable: false,
                // Mevcut (eski) oturumlar dogrulanmis kabul edilir; yeni oturumlarin degerini uygulama yazar.
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "VerificationIssues",
                schema: "workout",
                table: "WorkoutSession",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);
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
