using MerfitCustomerApi.Domain.Entities;
using MerfitCustomerApi.Domain.Entities.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MerfitCustomerApi.Infrastructure.Configurations;

/// <summary>
/// Yemek fotografi analizi. Status iyimser eszamanlilik belirtecidir: ayni analiz icin eszamanli iki onaydan
/// yalnizca biri Analyzed -> Confirmed gecisini yapar, digeri yeni ogun kaydi olusturmaz.
/// </summary>
public class FoodPhotoAnalysisConfiguration : IEntityTypeConfiguration<FoodPhotoAnalysis>
{
    public void Configure(EntityTypeBuilder<FoodPhotoAnalysis> builder)
    {
        builder.ToTable("FoodAnalysis", "nutrition", table =>
        {
            table.HasCheckConstraint("CK_FoodAnalysis_Tokens_NonNegative", "\"InputTokens\" >= 0 AND \"OutputTokens\" >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Status).HasConversion<string>().IsRequired().HasMaxLength(20).IsConcurrencyToken();
        builder.Property(x => x.ImageSha256).IsRequired().HasMaxLength(64);
        builder.Property(x => x.ImageMimeType).IsRequired().HasMaxLength(20);
        builder.Property(x => x.Provider).IsRequired().HasMaxLength(30);
        builder.Property(x => x.Model).IsRequired().HasMaxLength(80);
        builder.Property(x => x.EstimatedCostUsd).HasPrecision(12, 6);
        builder.Property(x => x.MealName).HasMaxLength(120);
        builder.Property(x => x.OverallConfidence).HasPrecision(4, 2);
        builder.Property(x => x.ImageQuality).HasMaxLength(20);
        builder.Property(x => x.ClarificationQuestion).HasMaxLength(200);
        builder.Property(x => x.FailureReason).HasMaxLength(100);
        builder.Property(x => x.ConfirmedMealType).HasMaxLength(20);

        // Kota, gecmis ve maliyet raporu sorgulari.
        builder.HasIndex(x => new { x.UserId, x.CreatedAt });
        // Ayni fotografin tekrar analizini engelleme.
        builder.HasIndex(x => new { x.UserId, x.ImageSha256 });
        builder.HasIndex(x => x.CreatedAt);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<AiGenerationRequest>()
            .WithMany()
            .HasForeignKey(x => x.AiGenerationRequestId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

/// <summary>
/// Analiz kalemi. Kaynak "None" ise 100 g degerlerinin hepsi bos, aksi halde hepsi dolu olmalidir: farkli
/// kaynaklarin degerleri ya da eksik degerler veritabani seviyesinde engellenir.
/// </summary>
public class FoodPhotoAnalysisItemConfiguration : IEntityTypeConfiguration<FoodPhotoAnalysisItem>
{
    public void Configure(EntityTypeBuilder<FoodPhotoAnalysisItem> builder)
    {
        builder.ToTable("FoodAnalysisItem", "nutrition", table =>
        {
            table.HasCheckConstraint("CK_FoodAnalysisItem_Nutrition_SingleSource",
                "(\"Source\" = 'None' AND \"CaloriesPer100g\" IS NULL AND \"ProteinPer100g\" IS NULL AND \"CarbsPer100g\" IS NULL AND \"FatPer100g\" IS NULL) OR " +
                "(\"Source\" <> 'None' AND \"CaloriesPer100g\" IS NOT NULL AND \"ProteinPer100g\" IS NOT NULL AND \"CarbsPer100g\" IS NOT NULL AND \"FatPer100g\" IS NOT NULL)");
            table.HasCheckConstraint("CK_FoodAnalysisItem_Grams_Range", "\"Grams\" >= 1 AND \"Grams\" <= 3000");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Name).IsRequired().HasMaxLength(80);
        builder.Property(x => x.EnglishName).HasMaxLength(80);
        builder.Property(x => x.GenericName).HasMaxLength(80);
        builder.Property(x => x.PreparationMethod).IsRequired().HasMaxLength(20);
        builder.Property(x => x.CookingState).IsRequired().HasMaxLength(10);
        builder.Property(x => x.EstimatedGrams).HasPrecision(7, 1);
        builder.Property(x => x.MinGrams).HasPrecision(7, 1);
        builder.Property(x => x.MaxGrams).HasPrecision(7, 1);
        builder.Property(x => x.Grams).HasPrecision(7, 1);
        builder.Property(x => x.Confidence).HasPrecision(4, 2);
        builder.Property(x => x.PortionUncertainty).IsRequired().HasMaxLength(10);
        builder.Property(x => x.Uncertainty).HasMaxLength(200);
        builder.Property(x => x.EnergyDensity).HasMaxLength(12);
        builder.Property(x => x.Source).HasConversion<string>().IsRequired().HasMaxLength(20);
        builder.Property(x => x.ExternalId).HasMaxLength(40);
        builder.Property(x => x.MatchedName).HasMaxLength(200);
        builder.Property(x => x.CaloriesPer100g).HasPrecision(7, 2);
        builder.Property(x => x.ProteinPer100g).HasPrecision(7, 2);
        builder.Property(x => x.CarbsPer100g).HasPrecision(7, 2);
        builder.Property(x => x.FatPer100g).HasPrecision(7, 2);

        builder.HasIndex(x => new { x.FoodAnalysisId, x.Position }).IsUnique();

        builder.HasOne<FoodPhotoAnalysis>()
            .WithMany()
            .HasForeignKey(x => x.FoodAnalysisId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Food>()
            .WithMany()
            .HasForeignKey(x => x.SourceFoodId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne<MealItem>()
            .WithMany()
            .HasForeignKey(x => x.MealItemId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

/// <summary>Harici besin sorgusu onbellegi: kaynak + sorgu anahtari basina tek kayit.</summary>
public class FoodNutritionCacheEntryConfiguration : IEntityTypeConfiguration<FoodNutritionCacheEntry>
{
    public void Configure(EntityTypeBuilder<FoodNutritionCacheEntry> builder)
    {
        builder.ToTable("FoodNutritionCache", "nutrition");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Source).HasConversion<string>().IsRequired().HasMaxLength(20);
        builder.Property(x => x.QueryKey).IsRequired().HasMaxLength(200);
        builder.Property(x => x.ExternalId).HasMaxLength(40);
        builder.Property(x => x.Name).HasMaxLength(200);
        builder.Property(x => x.DataType).HasMaxLength(40);
        builder.Property(x => x.CaloriesPer100g).HasPrecision(7, 2);
        builder.Property(x => x.ProteinPer100g).HasPrecision(7, 2);
        builder.Property(x => x.CarbsPer100g).HasPrecision(7, 2);
        builder.Property(x => x.FatPer100g).HasPrecision(7, 2);

        builder.HasIndex(x => new { x.Source, x.QueryKey }).IsUnique();
        builder.HasIndex(x => x.ExpiresAt);
    }
}
