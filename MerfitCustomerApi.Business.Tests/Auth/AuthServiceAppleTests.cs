using MerfitCustomerApi.Business.Common;
using MerfitCustomerApi.Business.Dtos.Auth;
using MerfitCustomerApi.Business.Interfaces.Services;
using MerfitCustomerApi.Business.Services;
using MerfitCustomerApi.Business.Services.Auth;
using MerfitCustomerApi.Business.Services.Nutrition;
using MerfitCustomerApi.Business.Tests.AccountEmail;
using MerfitCustomerApi.Business.Tests.TestHelpers;
using MerfitCustomerApi.Domain.Entities;
using MerfitCustomerApi.Domain.Exceptions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace MerfitCustomerApi.Business.Tests.Auth;

/// <summary>
/// Apple ile giris/kayit: Google akisiyla ayni kurallar (bagli hesap, dogrulanmis e-postali hesaba baglama, kayit
/// gerektiginde on doldurma) ve Apple'a ozgu durumlar (ad yalnizca istemciden gelir, e-posta token'da olmayabilir).
/// </summary>
public class AuthServiceAppleTests
{
    private const string Token = "apple-identity-token";

    private sealed class Fixture
    {
        public InMemoryUnitOfWork Db { get; } = new();
        public Mock<IAppleIdTokenValidator> Apple { get; } = new();
        public AuthService Service { get; }

        public Fixture()
        {
            Db.Register<ApplicationUser>().Register<UserProfile>().Register<UserEquipment>().Register<UserGoal>()
                .Register<BodyMeasurement>().Register<NutritionGoal>().Register<PersonalizationJob>()
                .Register<UserRefreshToken>().Register<UserAccountToken>().Register<ExternalLogin>();

            var tokenService = new Mock<ITokenService>();
            tokenService.Setup(t => t.GenerateAccessToken(It.IsAny<ApplicationUser>())).Returns(("access", DateTime.UtcNow.AddHours(1)));
            tokenService.Setup(t => t.GenerateRefreshToken()).Returns(() => Guid.NewGuid().ToString("N"));
            var calculator = new Mock<INutritionCalculator>();
            calculator.Setup(c => c.Calculate(It.IsAny<UserProfile>(), It.IsAny<MerfitCustomerApi.Business.Services.BodyComposition.BodyFatAssessment?>())).Returns(new NutritionCalculationResult { DailyCalories = 2000 });

            var accountEmails = new AccountEmailService(Db.Object, new FakeEmailSender(), Options.Create(new AccountEmailOptions()), TimeProvider.System, NullLogger<AccountEmailService>.Instance);
            Service = new AuthService(Db.Object, tokenService.Object, calculator.Object, Options.Create(new JwtSettings { RefreshTokenExpirationDays = 30 }),
                accountEmails, Mock.Of<IGoogleIdTokenValidator>(), appleIdTokenValidator: Apple.Object);
            AppleReturns(new AppleIdentity("apple-sub-1", "x1y2@privaterelay.appleid.com", EmailVerified: true));
        }

        public void AppleReturns(AppleIdentity identity) =>
            Apple.Setup(a => a.ValidateAsync(Token, It.IsAny<CancellationToken>())).ReturnsAsync(identity);
    }

    private static AppleRegisterRequest Register(string username = "mert_a") => new()
    {
        IdentityToken = Token, FirstName = "Mert", LastName = "Akpınar", Username = username,
        HeightUnit = "cm", HeightCm = 180, WeightUnit = "kg", Weight = 78, Goal = "build_muscle",
    };

    [Fact]
    public async Task SignIn_WithoutAccount_RequiresRegistrationWithNamesFromClient()
    {
        var fx = new Fixture();

        var result = await fx.Service.AppleSignInAsync(new AppleSignInRequest { IdentityToken = Token, FirstName = " Mert ", LastName = "Akpınar" }, null);

        Assert.True(result.RegistrationRequired);
        Assert.Equal("x1y2@privaterelay.appleid.com", result.Profile!.Email);
        Assert.Equal("Mert", result.Profile.FirstName);
        Assert.Equal("Akpınar", result.Profile.LastName);
        Assert.Empty(fx.Db.Set<ApplicationUser>());
    }

    [Fact]
    public async Task Register_CreatesVerifiedAccountLinkedToApple_ThenSignInWorksWithoutEmail()
    {
        var fx = new Fixture();

        var registered = await fx.Service.AppleRegisterAsync(Register(), null);

        Assert.True(registered.IsNewUser);
        Assert.True(registered.EmailConfirmed);
        var link = Assert.Single(fx.Db.Set<ExternalLogin>());
        Assert.Equal(AuthService.AppleProvider, link.Provider);
        Assert.Equal("apple-sub-1", link.ProviderUserId);

        // Sonraki girislerde Apple e-postayi vermese de bagli hesap bulunur.
        fx.AppleReturns(new AppleIdentity("apple-sub-1", null, EmailVerified: false));
        var signIn = await fx.Service.AppleSignInAsync(new AppleSignInRequest { IdentityToken = Token }, null);

        Assert.False(signIn.RegistrationRequired);
        Assert.Equal(registered.UserId, signIn.Auth!.UserId);
    }

    [Fact]
    public async Task SignIn_WithExistingVerifiedEmailAccount_LinksApple()
    {
        var fx = new Fixture();
        fx.Db.Set<ApplicationUser>().Add(new ApplicationUser { Id = 7, Email = "mert@icloud.com", NormalizedEmail = "MERT@ICLOUD.COM", EmailConfirmed = true, IsActive = true, PasswordHash = "x" });
        fx.AppleReturns(new AppleIdentity("apple-sub-2", "mert@icloud.com", EmailVerified: true));

        var result = await fx.Service.AppleSignInAsync(new AppleSignInRequest { IdentityToken = Token }, null);

        Assert.Equal(7, result.Auth!.UserId);
        Assert.Equal(AuthService.AppleProvider, Assert.Single(fx.Db.Set<ExternalLogin>()).Provider);
    }

    [Fact]
    public async Task GoogleLinkWithSameSubject_IsNotUsedForApple()
    {
        var fx = new Fixture();
        fx.Db.Set<ApplicationUser>().Add(new ApplicationUser { Id = 9, Email = "g@gmail.com", NormalizedEmail = "G@GMAIL.COM", IsActive = true, PasswordHash = "x" });
        fx.Db.Set<ExternalLogin>().Add(new ExternalLogin { Id = 1, UserId = 9, Provider = AuthService.GoogleProvider, ProviderUserId = "apple-sub-1" });

        var result = await fx.Service.AppleSignInAsync(new AppleSignInRequest { IdentityToken = Token }, null);

        Assert.True(result.RegistrationRequired);
    }

    [Fact]
    public async Task SignIn_WithoutEmailAndWithoutLink_IsRejected()
    {
        var fx = new Fixture();
        fx.AppleReturns(new AppleIdentity("apple-sub-3", null, EmailVerified: false));

        await Assert.ThrowsAsync<UnauthorizedException>(() => fx.Service.AppleSignInAsync(new AppleSignInRequest { IdentityToken = Token }, null));
    }

    [Fact]
    public async Task WithoutValidator_Returns503()
    {
        var db = new InMemoryUnitOfWork();
        var service = new AuthService(db.Object, Mock.Of<ITokenService>(), Mock.Of<INutritionCalculator>(),
            Options.Create(new JwtSettings()), Mock.Of<IAccountEmailService>(), Mock.Of<IGoogleIdTokenValidator>());

        await Assert.ThrowsAsync<ExternalServiceUnavailableException>(() => service.AppleSignInAsync(new AppleSignInRequest { IdentityToken = Token }, null));
    }
}
