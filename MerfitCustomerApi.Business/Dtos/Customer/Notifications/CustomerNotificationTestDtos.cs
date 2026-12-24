namespace MerfitCustomerApi.Business.Dtos.Customer.Notifications;

/// <summary>POST /api/notifications/test yaniti: test bildiriminin her cihaz icin sonucu ve teshis.</summary>
public class CustomerNotificationTestResultDto
{
    /// <summary>Uygulama ici gelen kutusuna eklenen test kaydi.</summary>
    public long NotificationId { get; set; }

    /// <summary>Hesabin push ana anahtari acik mi (Profil > Bildirimler).</summary>
    public bool PushEnabled { get; set; }

    /// <summary>Bu hesaba kayitli aktif cihaz (push token'i) sayisi.</summary>
    public int ActiveDeviceCount { get; set; }

    /// <summary>Herhangi bir cihaza Expo tarafindan kabul edildi mi.</summary>
    public bool AnyAccepted { get; set; }

    /// <summary>
    /// Ozet teshis kodu: Ok, PushDisabled, NoDevice, Rejected (Expo reddetti), ProviderError
    /// (Expo kabul etti ama APNs/FCM hata dondurdu, orn. InvalidCredentials), Pending (makbuz henuz hazir degil).
    /// </summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Kullaniciya gosterilecek Turkce aciklama.</summary>
    public string Message { get; set; } = string.Empty;

    public List<CustomerNotificationTestDeviceDto> Devices { get; set; } = new();
}

public class CustomerNotificationTestDeviceDto
{
    public long DeviceId { get; set; }
    public string Platform { get; set; } = string.Empty;
    public string? DeviceName { get; set; }
    public string? AppVersion { get; set; }
    public DateTime? LastSeenAt { get; set; }

    /// <summary>Accepted, Rejected, Transient.</summary>
    public string SendOutcome { get; set; } = string.Empty;

    /// <summary>Ok, Error veya null (makbuz henuz yok).</summary>
    public string? ReceiptStatus { get; set; }

    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
}
