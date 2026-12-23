namespace MerfitCustomerApi.Business.Interfaces.Services;

/// <summary>
/// Mobil uygulamanin Sign in with Apple'dan aldigi identity token'i dogrular (imza, iss, aud, sure).
/// </summary>
public interface IAppleIdTokenValidator
{
    /// <summary>
    /// Token gecerliyse icindeki kimligi doner.
    /// </summary>
    /// <exception cref="Domain.Exceptions.UnauthorizedException">Token gecersiz, suresi dolmus veya baska bir uygulamaya aitse.</exception>
    /// <exception cref="Domain.Exceptions.ExternalServiceUnavailableException">Apple'in anahtarlarina ulasilamiyorsa.</exception>
    Task<AppleIdentity> ValidateAsync(string identityToken, CancellationToken cancellationToken = default);
}

/// <summary>Dogrulanmis Apple identity token'indan okunan kimlik.</summary>
/// <param name="Subject">Apple'in uygulama ekibine ozel, degismeyen kullanici kimligi ("sub").</param>
/// <param name="Email">Apple hesabinin e-postasi; kullanici "E-postami gizle" secerse privaterelay.appleid.com adresi. Token'da yoksa null.</param>
/// <param name="EmailVerified">Apple'a gore e-posta dogrulanmis mi ("email_verified").</param>
public sealed record AppleIdentity(string Subject, string? Email, bool EmailVerified);
