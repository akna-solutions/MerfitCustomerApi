using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MerfitCustomerApi.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FoodPhotoAnalysis : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FoodAnalysis",
                schema: "nutrition",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    AiGenerationRequestId = table.Column<long>(type: "bigint", nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ImageSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ImageMimeType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ImageWidth = table.Column<int>(type: "integer", nullable: false),
                    ImageHeight = table.Column<int>(type: "integer", nullable: false),
                    ImageBytes = table.Column<int>(type: "integer", nullable: false),
                    Provider = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Model = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    IsPaidTier = table.Column<bool>(type: "boolean", nullable: false),
                    InputTokens = table.Column<int>(type: "integer", nullable: false),
                    OutputTokens = table.Column<int>(type: "integer", nullable: false),
                    EstimatedCostUsd = table.Column<decimal>(type: "numeric(12,6)", precision: 12, scale: 6, nullable: true),
                    DurationMs = table.Column<int>(type: "integer", nullable: false),
                    MealName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    OverallConfidence = table.Column<decimal>(type: "numeric(4,2)", precision: 4, scale: 2, nullable: true),
                    ImageQuality = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    ClarificationQuestion = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    UnidentifiedItems = table.Column<List<string>>(type: "text[]", nullable: false),
                    FailureReason = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ConfirmedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ConfirmedMealType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    ConfirmedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedUser = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedUser = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FoodAnalysis", x => x.Id);
                    table.CheckConstraint("CK_FoodAnalysis_Tokens_NonNegative", "\"InputTokens\" >= 0 AND \"OutputTokens\" >= 0");
                    table.ForeignKey(
                        name: "FK_FoodAnalysis_AiGenerationRequest_AiGenerationRequestId",
                        column: x => x.AiGenerationRequestId,
                        principalSchema: "ai",
                        principalTable: "AiGenerationRequest",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_FoodAnalysis_ApplicationUser_UserId",
                        column: x => x.UserId,
                        principalSchema: "authentication",
                        principalTable: "ApplicationUser",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FoodNutritionCache",
                schema: "nutrition",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    QueryKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Found = table.Column<bool>(type: "boolean", nullable: false),
                    ExternalId = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    DataType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    CaloriesPer100g = table.Column<decimal>(type: "numeric(7,2)", precision: 7, scale: 2, nullable: true),
                    ProteinPer100g = table.Column<decimal>(type: "numeric(7,2)", precision: 7, scale: 2, nullable: true),
                    CarbsPer100g = table.Column<decimal>(type: "numeric(7,2)", precision: 7, scale: 2, nullable: true),
                    FatPer100g = table.Column<decimal>(type: "numeric(7,2)", precision: 7, scale: 2, nullable: true),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedUser = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedUser = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FoodNutritionCache", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FoodAnalysisItem",
                schema: "nutrition",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    FoodAnalysisId = table.Column<long>(type: "bigint", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    EnglishName = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    GenericName = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    PreparationMethod = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CookingState = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    EstimatedGrams = table.Column<decimal>(type: "numeric(7,1)", precision: 7, scale: 1, nullable: false),
                    MinGrams = table.Column<decimal>(type: "numeric(7,1)", precision: 7, scale: 1, nullable: false),
                    MaxGrams = table.Column<decimal>(type: "numeric(7,1)", precision: 7, scale: 1, nullable: false),
                    Grams = table.Column<decimal>(type: "numeric(7,1)", precision: 7, scale: 1, nullable: false),
                    Confidence = table.Column<decimal>(type: "numeric(4,2)", precision: 4, scale: 2, nullable: false),
                    PortionUncertainty = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Uncertainty = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    PossibleIngredients = table.Column<List<string>>(type: "text[]", nullable: false),
                    MayContainHiddenFat = table.Column<bool>(type: "boolean", nullable: false),
                    EnergyDensity = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true),
                    Source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SourceFoodId = table.Column<long>(type: "bigint", nullable: true),
                    ExternalId = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    MatchedName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CaloriesPer100g = table.Column<decimal>(type: "numeric(7,2)", precision: 7, scale: 2, nullable: true),
                    ProteinPer100g = table.Column<decimal>(type: "numeric(7,2)", precision: 7, scale: 2, nullable: true),
                    CarbsPer100g = table.Column<decimal>(type: "numeric(7,2)", precision: 7, scale: 2, nullable: true),
                    FatPer100g = table.Column<decimal>(type: "numeric(7,2)", precision: 7, scale: 2, nullable: true),
                    IsUserAdded = table.Column<bool>(type: "boolean", nullable: false),
                    IsUserEdited = table.Column<bool>(type: "boolean", nullable: false),
                    MealItemId = table.Column<long>(type: "bigint", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedUser = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedUser = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FoodAnalysisItem", x => x.Id);
                    table.CheckConstraint("CK_FoodAnalysisItem_Grams_Range", "\"Grams\" >= 1 AND \"Grams\" <= 3000");
                    table.CheckConstraint("CK_FoodAnalysisItem_Nutrition_SingleSource", "(\"Source\" = 'None' AND \"CaloriesPer100g\" IS NULL AND \"ProteinPer100g\" IS NULL AND \"CarbsPer100g\" IS NULL AND \"FatPer100g\" IS NULL) OR (\"Source\" <> 'None' AND \"CaloriesPer100g\" IS NOT NULL AND \"ProteinPer100g\" IS NOT NULL AND \"CarbsPer100g\" IS NOT NULL AND \"FatPer100g\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_FoodAnalysisItem_FoodAnalysis_FoodAnalysisId",
                        column: x => x.FoodAnalysisId,
                        principalSchema: "nutrition",
                        principalTable: "FoodAnalysis",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FoodAnalysisItem_Food_SourceFoodId",
                        column: x => x.SourceFoodId,
                        principalSchema: "nutrition",
                        principalTable: "Food",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_FoodAnalysisItem_MealItem_MealItemId",
                        column: x => x.MealItemId,
                        principalSchema: "nutrition",
                        principalTable: "MealItem",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FoodAnalysis_AiGenerationRequestId",
                schema: "nutrition",
                table: "FoodAnalysis",
                column: "AiGenerationRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_FoodAnalysis_CreatedAt",
                schema: "nutrition",
                table: "FoodAnalysis",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_FoodAnalysis_UserId_CreatedAt",
                schema: "nutrition",
                table: "FoodAnalysis",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_FoodAnalysis_UserId_ImageSha256",
                schema: "nutrition",
                table: "FoodAnalysis",
                columns: new[] { "UserId", "ImageSha256" });

            migrationBuilder.CreateIndex(
                name: "IX_FoodAnalysisItem_FoodAnalysisId_Position",
                schema: "nutrition",
                table: "FoodAnalysisItem",
                columns: new[] { "FoodAnalysisId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FoodAnalysisItem_MealItemId",
                schema: "nutrition",
                table: "FoodAnalysisItem",
                column: "MealItemId");

            migrationBuilder.CreateIndex(
                name: "IX_FoodAnalysisItem_SourceFoodId",
                schema: "nutrition",
                table: "FoodAnalysisItem",
                column: "SourceFoodId");

            migrationBuilder.CreateIndex(
                name: "IX_FoodNutritionCache_ExpiresAt",
                schema: "nutrition",
                table: "FoodNutritionCache",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_FoodNutritionCache_Source_QueryKey",
                schema: "nutrition",
                table: "FoodNutritionCache",
                columns: new[] { "Source", "QueryKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FoodAnalysisItem",
                schema: "nutrition");

            migrationBuilder.DropTable(
                name: "FoodNutritionCache",
                schema: "nutrition");

            migrationBuilder.DropTable(
                name: "FoodAnalysis",
                schema: "nutrition");
        }
    }
}
