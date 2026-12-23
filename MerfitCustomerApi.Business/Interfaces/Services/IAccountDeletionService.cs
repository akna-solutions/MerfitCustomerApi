namespace MerfitCustomerApi.Business.Interfaces.Services;

/// <summary>
/// Kullanicinin kendi hesabini uygulama icinden silmesi (App Store 5.1.1(v), Google Play hesap silme sarti, KVKK).
/// </summary>
public interface IAccountDeletionService
{
    /// <summary>
    /// Hesabi kalici olarak kapatir: kimlik bilgileri (e-posta, telefon, ad, kullanici adi, profil fotografi, dogum
    /// tarihi) geri donulemez sekilde silinir, harici girisler, cihazlar, adresler, sepet ve favoriler kaldirilir, tum
    /// oturumlar kapatilir. Siparis kayitlari yasal saklama icin anonim olarak kalir. Zaten silinmis hesapta hicbir
    /// sey yapmaz.
    /// </summary>
    Task DeleteAccountAsync(long userId, string? ipAddress, CancellationToken cancellationToken = default);
}
