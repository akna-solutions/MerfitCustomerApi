using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using MerfitCustomerApi.Business.Common;
using MerfitCustomerApi.Business.Interfaces.Services;
using MerfitCustomerApi.Domain.Exceptions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace MerfitCustomerApi.Business.Services.Auth;

/// <summary>
/// Apple identity token'ini dogrular: imza Apple'in yayinladigi JWKS anahtarlariyla (onbellekli) kontrol edilir;
/// iss (https://appleid.apple.com), aud (AppleAuth:ClientIds, varsayilan bundle id) ve exp alanlari zorunludur.
/// </summary>
public class AppleIdTokenValidator : IAppleIdTokenValidator
{
    public const string Issuer = "https://appleid.apple.com";

    private const string UnavailableMessage = "Apple ile giriş şu anda kullanılamıyor.";
    private const string InvalidTokenMessage = "Apple ile giriş doğrulanamadı. Lütfen tekrar dene.";

    private readonly HttpClient _httpClient;
    private readonly AppleAuthOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AppleIdTokenValidator> _logger;
    private readonly SemaphoreSlim _keysLock = new(1, 1);
    private IReadOnlyList<SecurityKey>? _keys;
    private DateTimeOffset _keysFetchedAt;

    public AppleIdTokenValidator(HttpClient httpClient, IOptions<AppleAuthOptions> options, TimeProvider timeProvider, ILogger<AppleIdTokenValidator> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    private IReadOnlyList<string> Audiences
    {
        get
        {
            var ids = _options.ClientIds.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToList();
            return ids.Count > 0 ? ids : new[] { AppleAuthOptions.DefaultBundleId };
        }
    }

    public async Task<AppleIdentity> ValidateAsync(string identityToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(identityToken))
        {
            throw new UnauthorizedException(InvalidTokenMessage);
        }

        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        string? kid;
        try
        {
            kid = handler.ReadJwtToken(identityToken).Header.Kid;
        }
        catch (ArgumentException)
        {
            throw new UnauthorizedException(InvalidTokenMessage);
        }

        var keys = await GetKeysAsync(forceRefresh: false, cancellationToken);
        if (kid is not null && keys.All(k => k.KeyId != kid))
        {
            // Apple anahtarlarini donusturmus olabilir; bir kez yenileyip tekrar dene.
            keys = await GetKeysAsync(forceRefresh: true, cancellationToken);
        }

        ClaimsPrincipal principal;
        try
        {
            principal = handler.ValidateToken(identityToken, new TokenValidationParameters
            {
                ValidIssuer = Issuer,
                ValidAudiences = Audiences,
                IssuerSigningKeys = keys,
                ValidateIssuerSigningKey = true,
                RequireExpirationTime = true,
                RequireSignedTokens = true,
                ClockSkew = _options.ClockSkew,
                LifetimeValidator = (notBefore, expires, _, parameters) =>
                {
                    var now = _timeProvider.GetUtcNow().UtcDateTime;
                    return expires is not null && expires.Value + parameters.ClockSkew >= now
                        && (notBefore is null || notBefore.Value - parameters.ClockSkew <= now);
                },
            }, out _);
        }
        catch (Exception ex) when (ex is SecurityTokenException or ArgumentException)
        {
            // Token'in kendisi loglanmaz.
            _logger.LogInformation("Gecersiz Apple identity token: {Reason}", ex.GetType().Name);
            throw new UnauthorizedException(InvalidTokenMessage);
        }

        var subject = principal.FindFirst("sub")?.Value;
        if (string.IsNullOrWhiteSpace(subject))
        {
            throw new UnauthorizedException(InvalidTokenMessage);
        }

        var email = principal.FindFirst("email")?.Value?.Trim();
        // Apple "email_verified" alanini string ("true") veya bool olarak gonderebilir.
        var emailVerified = string.Equals(principal.FindFirst("email_verified")?.Value, "true", StringComparison.OrdinalIgnoreCase);

        return new AppleIdentity(subject, string.IsNullOrEmpty(email) ? null : email, emailVerified);
    }

    private async Task<IReadOnlyList<SecurityKey>> GetKeysAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        if (!forceRefresh && _keys is not null && now - _keysFetchedAt < _options.KeysCacheDuration)
        {
            return _keys;
        }

        await _keysLock.WaitAsync(cancellationToken);
        try
        {
            if (!forceRefresh && _keys is not null && now - _keysFetchedAt < _options.KeysCacheDuration)
            {
                return _keys;
            }

            string json;
            try
            {
                json = await _httpClient.GetStringAsync(_options.KeysUrl, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                if (_keys is not null)
                {
                    _logger.LogWarning(ex, "Apple anahtarlari yenilenemedi; onbellekteki anahtarlar kullaniliyor.");
                    return _keys;
                }

                _logger.LogWarning(ex, "Apple anahtarlari alinamadi.");
                throw new ExternalServiceUnavailableException(UnavailableMessage, ex);
            }

            _keys = new JsonWebKeySet(json).GetSigningKeys().ToList();
            _keysFetchedAt = now;
            return _keys;
        }
        finally
        {
            _keysLock.Release();
        }
    }
}
