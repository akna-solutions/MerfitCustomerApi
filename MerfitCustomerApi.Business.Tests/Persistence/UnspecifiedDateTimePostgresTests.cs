using MerfitCustomerApi.Business.Tests.Notifications;
using MerfitCustomerApi.Domain.Entities;
using MerfitCustomerApi.Domain.Entities.Enums;
using MerfitCustomerApi.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace MerfitCustomerApi.Business.Tests.Persistence;

/// <summary>
/// Yalnizca MERFIT_TEST_POSTGRES tanimliysa calisir. Canlida "timestamp without time zone" kolonlardan okunan
/// tarihler Kind=Unspecified gelir; Update() ile yeniden yazilinca Npgsql hata veriyordu (kisisel program
/// olusturma, 2027-01-02). AppDbContext kaydetmeden once bunlari UTC olarak isaretler.
/// </summary>
public class UnspecifiedDateTimePostgresTests
{
    private static AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(Environment.GetEnvironmentVariable(PostgresNotificationQueueTests.ConnectionVariable)).Options);

    [Fact]
    public async Task Update_with_unspecified_kind_dates_is_saved_as_utc()
    {
        if (Environment.GetEnvironmentVariable(PostgresNotificationQueueTests.ConnectionVariable) is null) return;

        long planId;
        await using (var db = CreateContext())
        {
            await db.Database.EnsureCreatedAsync();
            var email = $"kind-{Guid.NewGuid():N}@test.local";
            var user = new ApplicationUser
            {
                Email = email, NormalizedEmail = email.ToUpperInvariant(), UserName = email, NormalizedUserName = email.ToUpperInvariant(),
                PasswordHash = "x", IsActive = true, Role = UserRole.User, CreatedAt = DateTime.UtcNow,
            };
            db.ApplicationUsers.Add(user);
            await db.SaveChangesAsync();

            var plan = new WorkoutPlan { UserId = user.Id, Name = "Eski plan", StartDate = DateTime.UtcNow, IsActive = true, CreatedAt = DateTime.UtcNow };
            db.Set<WorkoutPlan>().Add(plan);
            await db.SaveChangesAsync();
            planId = plan.Id;
        }

        var legacyStart = new DateTime(2026, 12, 1, 8, 30, 0, DateTimeKind.Unspecified);
        await using (var db = CreateContext())
        {
            var plan = await db.Set<WorkoutPlan>().AsNoTracking().SingleAsync(p => p.Id == planId);
            plan.StartDate = legacyStart;
            plan.CreatedAt = DateTime.SpecifyKind(plan.CreatedAt, DateTimeKind.Unspecified);
            plan.IsActive = false;
            plan.UpdatedAt = DateTime.UtcNow;
            db.Set<WorkoutPlan>().Update(plan);

            await db.SaveChangesAsync();
        }

        await using (var db = CreateContext())
        {
            var saved = await db.Set<WorkoutPlan>().AsNoTracking().SingleAsync(p => p.Id == planId);
            Assert.False(saved.IsActive);
            Assert.Equal(DateTime.SpecifyKind(legacyStart, DateTimeKind.Utc), saved.StartDate);
        }
    }
}
