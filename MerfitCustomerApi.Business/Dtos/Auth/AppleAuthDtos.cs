using System.ComponentModel.DataAnnotations;

namespace MerfitCustomerApi.Business.Dtos.Auth;

/// <summary>
/// Apple ile giris istegi. Apple ad/soyadi token'a koymaz; yalnizca ilk yetkilendirmede uygulamaya verir. Uygulama
/// bunlari gonderirse hesap yoksa onboarding'i on doldurmak icin geri doner.
/// </summary>
public class AppleSignInRequest
{
    [Required(ErrorMessage = "Apple kimlik bilgisi zorunludur.")]
    [StringLength(8192)]
    public string IdentityToken { get; set; } = string.Empty;

    [StringLength(100)]
    public string? FirstName { get; set; }

    [StringLength(100)]
    public string? LastName { get; set; }
}

/// <summary>Apple ile kayit (onboarding'in son adimi): onboarding alanlari + identity token.</summary>
public class AppleRegisterRequest : AccountProfileRequest
{
    [Required(ErrorMessage = "Apple kimlik bilgisi zorunludur.")]
    [StringLength(8192)]
    public string IdentityToken { get; set; } = string.Empty;
}
