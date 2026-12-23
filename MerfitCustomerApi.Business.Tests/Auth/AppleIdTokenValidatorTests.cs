using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using MerfitCustomerApi.Business.Common;
using MerfitCustomerApi.Business.Services.Auth;
using MerfitCustomerApi.Domain.Exceptions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace MerfitCustomerApi.Business.Tests.Auth;

/// <summary>
/// Apple identity token dogrulamasi: Apple'in JWKS'i sahte bir HTTP yanitiyla verilir, token'lar ayni RSA anahtariyla
/// imzalanir. Imza, iss, aud ve sure kontrolleri ile anahtar onbellegi/yenilemesi denetlenir.
/// </summary>
public class AppleIdTokenValidatorTests
{
    private const string Kid = "test-kid";

    private sealed class KeysHandler : HttpMessageHandler
    {
        public string Json { get; set; } = string.Empty;
        public int Calls { get; private set; }
        public bool Fail { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            if (Fail)
            {
                throw new HttpRequestException("offline");
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Json) });
        }
    }

    private readonly RSA _rsa = RSA.Create(2048);
    private readonly KeysHandler _handler = new();

    public AppleIdTokenValidatorTests()
    {
        _handler.Json = JwksFor(_rsa, Kid);
    }

    private static string JwksFor(RSA rsa, string kid)
    {
        var p = rsa.ExportParameters(false);
        return JsonSerializer.Serialize(new
        {
            keys = new[]
            {
                new { kty = "RSA", kid, use = "sig", alg = "RS256", n = Base64UrlEncoder.Encode(p.Modulus), e = Base64UrlEncoder.Encode(p.Exponent) },
            },
        });
    }

    private AppleIdTokenValidator CreateValidator(params string[] clientIds) => new(
        new HttpClient(_handler),
        Options.Create(new AppleAuthOptions { ClientIds = clientIds.ToList() }),
        TimeProvider.System,
        NullLogger<AppleIdTokenValidator>.Instance);

    private string Token(
        string audience = AppleAuthOptions.DefaultBundleId,
        string issuer = AppleIdTokenValidator.Issuer,
        DateTime? expires = null,
        RSA? key = null,
        string kid = Kid,
        string? email = "abc@privaterelay.appleid.com",
        object emailVerified = null!)
    {
        var claims = new List<Claim> { new("sub", "001234.apple-sub") };
        if (email is not null)
        {
            claims.Add(new Claim("email", email));
        }

        claims.Add(new Claim("email_verified", (emailVerified ?? "true").ToString()!.ToLowerInvariant()));

        var credentials = new SigningCredentials(new RsaSecurityKey(key ?? _rsa) { KeyId = kid }, SecurityAlgorithms.RsaSha256);
        var exp = expires ?? DateTime.UtcNow.AddMinutes(10);
        var jwt = new JwtSecurityToken(issuer, audience, claims, notBefore: exp.AddMinutes(-20), expires: exp, signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(jwt);
    }

    [Fact]
    public async Task ValidToken_ReturnsIdentity()
    {
        var identity = await CreateValidator().ValidateAsync(Token());

        Assert.Equal("001234.apple-sub", identity.Subject);
        Assert.Equal("abc@privaterelay.appleid.com", identity.Email);
        Assert.True(identity.EmailVerified);
    }

    [Fact]
    public async Task TokenWithoutEmail_ReturnsNullEmail()
    {
        var identity = await CreateValidator().ValidateAsync(Token(email: null));

        Assert.Null(identity.Email);
    }

    [Fact]
    public async Task ConfiguredClientIds_ReplaceDefaultBundleId()
    {
        var validator = CreateValidator("host.exp.Exponent");

        await validator.ValidateAsync(Token(audience: "host.exp.Exponent"));
        await Assert.ThrowsAsync<UnauthorizedException>(() => validator.ValidateAsync(Token()));
    }

    [Theory]
    [InlineData("com.other.app", AppleIdTokenValidator.Issuer)]
    [InlineData(AppleAuthOptions.DefaultBundleId, "https://evil.example.com")]
    public async Task WrongAudienceOrIssuer_IsRejected(string audience, string issuer)
    {
        await Assert.ThrowsAsync<UnauthorizedException>(() => CreateValidator().ValidateAsync(Token(audience: audience, issuer: issuer)));
    }

    [Fact]
    public async Task ExpiredToken_IsRejected()
    {
        await Assert.ThrowsAsync<UnauthorizedException>(() => CreateValidator().ValidateAsync(Token(expires: DateTime.UtcNow.AddHours(-1))));
    }

    [Fact]
    public async Task TokenSignedWithAnotherKey_IsRejected()
    {
        using var other = RSA.Create(2048);

        await Assert.ThrowsAsync<UnauthorizedException>(() => CreateValidator().ValidateAsync(Token(key: other)));
    }

    [Fact]
    public async Task Garbage_IsRejected()
    {
        await Assert.ThrowsAsync<UnauthorizedException>(() => CreateValidator().ValidateAsync("not-a-jwt"));
    }

    [Fact]
    public async Task Keys_AreCached_AndRefreshedForUnknownKid()
    {
        var validator = CreateValidator();
        await validator.ValidateAsync(Token());
        await validator.ValidateAsync(Token());
        Assert.Equal(1, _handler.Calls);

        // Apple anahtari donusturdu: yeni kid ile imzali token gelince anahtarlar bir kez yenilenir.
        using var rotated = RSA.Create(2048);
        _handler.Json = JwksFor(rotated, "rotated-kid");
        var identity = await validator.ValidateAsync(Token(key: rotated, kid: "rotated-kid"));

        Assert.Equal("001234.apple-sub", identity.Subject);
        Assert.Equal(2, _handler.Calls);
    }

    [Fact]
    public async Task KeysUnavailable_Throws503()
    {
        _handler.Fail = true;

        await Assert.ThrowsAsync<ExternalServiceUnavailableException>(() => CreateValidator().ValidateAsync(Token()));
    }
}
