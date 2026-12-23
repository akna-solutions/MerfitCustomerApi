namespace MerfitCustomerApi.Business.Common;

/// <summary>
/// appsettings.json icindeki "AppleAuth" bolumu: Apple ile giris (Sign in with Apple) ayarlari.
///
/// ClientIds, Apple identity token'inin "aud" alaninda kabul edilen kimliklerdir. Yerel iOS uygulamasinda bu,
/// uygulamanin bundle id'sidir (online.mbfit.app). Liste bos birakilirsa varsayilan bundle id kullanilir; Expo Go
/// ile test icin "host.exp.Exponent" eklenebilir (AppleAuth__ClientIds__1).
/// </summary>
public class AppleAuthOptions
{
    public const string SectionName = "AppleAuth";

    /// <summary>ClientIds bos oldugunda kabul edilen bundle id.</summary>
    public const string DefaultBundleId = "online.mbfit.app";

    public List<string> ClientIds { get; set; } = new();

    /// <summary>Apple'in imza anahtarlarinin (JWKS) adresi.</summary>
    public string KeysUrl { get; set; } = "https://appleid.apple.com/auth/keys";

    /// <summary>Anahtarlarin onbellekte tutulma suresi; bilinmeyen bir "kid" gelirse sure dolmadan yenilenir.</summary>
    public TimeSpan KeysCacheDuration { get; set; } = TimeSpan.FromHours(12);

    /// <summary>Sunucu ile Apple saatleri arasindaki kabul edilen fark (token exp/iat kontrolu).</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromMinutes(5);
}
