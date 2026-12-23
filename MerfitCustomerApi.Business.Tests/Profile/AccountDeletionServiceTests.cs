using MerfitCustomerApi.Business.Services.Profile;
using MerfitCustomerApi.Business.Tests.TestHelpers;
using MerfitCustomerApi.Domain.Entities;
using Xunit;

namespace MerfitCustomerApi.Business.Tests.Profile;

/// <summary>
/// Hesap silme: kimlik bilgileri anonimlestirilir, hesap kapatilir, kisisel yan kayitlar silinir, oturumlar kapanir.
/// </summary>
public class AccountDeletionServiceTests
{
    private const long UserId = 42;

    private static (InMemoryUnitOfWork Db, AccountDeletionService Service) Setup()
    {
        var db = new InMemoryUnitOfWork();
        db.Register<ExternalLogin>().Register<UserDevice>().Register<UserAccountToken>().Register<UserAddress>()
            .Register<FavoriteProduct>().Register<Cart>().Register<UserRefreshToken>();

        db.Set<ApplicationUser>().Add(new ApplicationUser
        {
            Id = UserId, Email = "mert@gmail.com", NormalizedEmail = "MERT@GMAIL.COM", UserName = "mert@gmail.com",
            NormalizedUserName = "MERT@GMAIL.COM", PasswordHash = "hash", PhoneNumber = "+905551112233", EmailConfirmed = true, IsActive = true,
        });
        db.Set<UserProfile>().Add(new UserProfile
        {
            Id = 1, UserId = UserId, FirstName = "Mert", LastName = "Akpınar", Username = "mert",
            ProfileImageUrl = "https://cdn/x.jpg", DateOfBirth = new DateTime(1995, 1, 1), HeightCm = 180,
        });
        db.Set<ExternalLogin>().Add(new ExternalLogin { Id = 1, UserId = UserId, Provider = "Apple", ProviderUserId = "sub" });
        db.Set<UserDevice>().Add(new UserDevice { Id = 1, UserId = UserId });
        db.Set<UserAddress>().Add(new UserAddress { Id = 1, UserId = UserId });
        db.Set<FavoriteProduct>().Add(new FavoriteProduct { Id = 1, UserId = UserId });
        db.Set<Cart>().Add(new Cart { Id = 1, UserId = UserId });
        db.Set<UserRefreshToken>().Add(new UserRefreshToken { Id = 1, UserId = UserId, IsRevoked = false });
        // Baska kullanicinin kayitlari etkilenmemeli.
        db.Set<UserDevice>().Add(new UserDevice { Id = 2, UserId = 99 });
        db.Set<UserRefreshToken>().Add(new UserRefreshToken { Id = 2, UserId = 99, IsRevoked = false });

        return (db, new AccountDeletionService(db.Object));
    }

    [Fact]
    public async Task Delete_AnonymizesIdentityAndRemovesPersonalRecords()
    {
        var (db, service) = Setup();

        await service.DeleteAccountAsync(UserId, "1.2.3.4");

        var user = Assert.Single(db.Set<ApplicationUser>());
        Assert.Equal("deleted-42@deleted.mbfit.online", user.Email);
        Assert.Equal("DELETED-42@DELETED.MBFIT.ONLINE", user.NormalizedEmail);
        Assert.Null(user.PhoneNumber);
        Assert.False(user.IsActive);
        Assert.NotNull(user.DeletedAt);
        Assert.False(BCrypt.Net.BCrypt.Verify("hash", user.PasswordHash));

        var profile = Assert.Single(db.Set<UserProfile>());
        Assert.Equal("deleted_42", profile.Username);
        Assert.Equal(AccountDeletionService.DeletedFirstName, profile.FirstName);
        Assert.Null(profile.ProfileImageUrl);
        Assert.Null(profile.DateOfBirth);

        Assert.Empty(db.Set<ExternalLogin>());
        Assert.Empty(db.Set<UserAddress>());
        Assert.Empty(db.Set<FavoriteProduct>());
        Assert.Empty(db.Set<Cart>());
        Assert.Equal(99, Assert.Single(db.Set<UserDevice>()).UserId);

        var tokens = db.Set<UserRefreshToken>();
        Assert.True(tokens.Single(t => t.UserId == UserId).IsRevoked);
        Assert.False(tokens.Single(t => t.UserId == 99).IsRevoked);
    }

    [Fact]
    public async Task Delete_IsIdempotent()
    {
        var (db, service) = Setup();
        await service.DeleteAccountAsync(UserId, null);
        var deletedAt = db.Set<ApplicationUser>().Single().DeletedAt;

        await service.DeleteAccountAsync(UserId, null);

        Assert.Equal(deletedAt, db.Set<ApplicationUser>().Single().DeletedAt);
    }

    [Fact]
    public async Task Delete_UnknownUser_DoesNothing()
    {
        var (_, service) = Setup();

        await service.DeleteAccountAsync(12345, null);
    }
}
