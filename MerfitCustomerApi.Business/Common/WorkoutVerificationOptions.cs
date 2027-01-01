namespace MerfitCustomerApi.Business.Common;

/// <summary>
/// appsettings.json "WorkoutVerification" bolumu: bir antrenman oturumunun gercekten yapildigini
/// sunucu tarafinda kontrol eden kurallarin esikleri. Kurallar yalnizca sunucu saatini ve kaydedilen
/// setleri kullanir; istemcinin gonderdigi sure tek basina kanit sayilmaz.
/// </summary>
public class WorkoutVerificationOptions
{
    public const string SectionName = "WorkoutVerification";

    /// <summary>false ise tum oturumlar dogrulanmis sayilir (acil kapatma anahtari).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Baslat ile tamamla arasindaki en kisa sunucu suresi (saniye).</summary>
    public int MinElapsedSeconds { get; set; } = 300;

    /// <summary>En az calisma seti (isinma disi, tamamlanmis). Hedef toplam set daha azsa o kullanilir.</summary>
    public int MinWorkingSets { get; set; } = 3;

    /// <summary>
    /// Ardisik setler arasindaki ortalama en kisa sure (saniye). Tum setler birkac saniye icinde
    /// girildiyse antrenman yapilmadan "tikla-gec" yapilmis kabul edilir.
    /// </summary>
    public int MinAverageSecondsBetweenSets { get; set; } = 15;

    /// <summary>Bir sette inandirici en yuksek tekrar.</summary>
    public int MaxRepsPerSet { get; set; } = 100;

    /// <summary>Bir sette inandirici en yuksek agirlik (kg).</summary>
    public decimal MaxWeightKg { get; set; } = 400m;

    /// <summary>
    /// Istemcinin bildirdigi sure ve sureli setlerin toplami, sunucu suresini bu kadar asabilir (saniye);
    /// saat farki ve ag gecikmesi icin pay.
    /// </summary>
    public int DurationToleranceSeconds { get; set; } = 120;

    /// <summary>Baska bir dogrulanmis oturumla bu kadardan fazla cakisma varsa oturum sayilmaz (saniye).</summary>
    public int MaxOverlapSeconds { get; set; } = 120;
}
