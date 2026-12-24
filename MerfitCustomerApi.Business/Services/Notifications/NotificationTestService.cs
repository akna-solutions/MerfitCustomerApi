using MerfitCustomerApi.Business.Dtos.Customer.Notifications;
using MerfitCustomerApi.Business.Interfaces.Services;
using MerfitCustomerApi.Business.Services.Notifications.Engine;
using MerfitCustomerApi.Domain.Entities;
using MerfitCustomerApi.Domain.Entities.Enums;
using MerfitCustomerApi.Domain.Exceptions;
using MerfitCustomerApi.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace MerfitCustomerApi.Business.Services.Notifications;

/// <summary>
/// "Test bildirimi gonder": gelen kutusuna bir kayit ekler ve kullanicinin aktif cihazlarina kuyruga girmeden
/// dogrudan push gonderir. Expo kabul ettikten kisa bir sure sonra makbuz bir kez sorgulanir; boylece APNs/FCM
/// kimlik bilgisi eksikligi (InvalidCredentials) gibi sorunlar 15 dakika beklemeden gorulur. Yalnizca kullanicinin
/// kendi cihazlarina gider; tercih ve sessiz saatler bilerek yok sayilir (kullanici istedi).
/// </summary>
public class NotificationTestService : INotificationTestService
{
    public const string TestTitle = "MB FIT test bildirimi";
    public const string TestBody = "Bu bildirimi görüyorsan anlık bildirimler bu cihazda çalışıyor.";
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(20);

    private readonly IUnitOfWork _unitOfWork;
    private readonly IPushNotificationService _push;
    private readonly INotificationPreferenceReader _preferences;
    private readonly TimeSpan _receiptDelay;

    public NotificationTestService(IUnitOfWork unitOfWork, IPushNotificationService push, INotificationPreferenceReader preferences)
        : this(unitOfWork, push, preferences, TimeSpan.FromSeconds(3))
    {
    }

    public NotificationTestService(IUnitOfWork unitOfWork, IPushNotificationService push, INotificationPreferenceReader preferences, TimeSpan receiptDelay)
    {
        _unitOfWork = unitOfWork;
        _push = push;
        _preferences = preferences;
        _receiptDelay = receiptDelay;
    }

    public async Task<CustomerNotificationTestResultDto> SendTestAsync(long userId, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var since = now - Cooldown;
        var recent = await _unitOfWork.Repository<Notification>().GetQueryable()
            .AnyAsync(n => n.UserId == userId && n.Type == NotificationType.System && n.Title == TestTitle && n.CreatedAt >= since, cancellationToken);
        if (recent)
        {
            throw new TooManyRequestsException("Birkaç saniye sonra tekrar dene.", Cooldown);
        }

        var notification = new Notification
        {
            UserId = userId,
            Type = NotificationType.System,
            Title = TestTitle,
            Body = TestBody,
            DataJson = NotificationNavigation.Screen("notifications"),
            CreatedAt = now,
        };
        await _unitOfWork.Repository<Notification>().AddAsync(notification, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var preferences = (await _preferences.GetPreferencesAsync(new[] { userId }, cancellationToken))[userId];
        var devices = await _unitOfWork.Repository<UserDevice>().GetQueryable()
            .Where(d => d.UserId == userId && d.IsActive)
            .OrderByDescending(d => d.LastSeenAt)
            .ToListAsync(cancellationToken);

        var result = new CustomerNotificationTestResultDto
        {
            NotificationId = notification.Id,
            PushEnabled = preferences.PushEnabled,
            ActiveDeviceCount = devices.Count,
        };

        if (devices.Count == 0)
        {
            result.Status = "NoDevice";
            result.Message = "Bu hesaba kayıtlı bir cihaz yok, bu yüzden telefona bildirim gönderilemedi. Bildirim izni verdiğinden emin ol, uygulamayı kapatıp yeniden aç. Expo Go veya simülatörde anlık bildirim çalışmaz; TestFlight/App Store sürümünü kullan.";
            return result;
        }

        var data = new Dictionary<string, string>
        {
            ["screen"] = "notifications",
            ["notificationId"] = notification.Id.ToString(),
            ["type"] = NotificationType.System.ToString(),
            ["app"] = NotificationApps.Key(NotificationApp.MbFit),
        };
        var messages = devices.Select(d => new PushMessage(d.DeviceToken, TestTitle, TestBody, data)).ToList();
        var sendResults = await _push.SendAsync(messages, cancellationToken);

        var deviceResults = devices.Select((d, i) =>
        {
            var r = i < sendResults.Count ? sendResults[i] : new PushSendResult(PushSendOutcome.Transient, ErrorCode: PushErrorCodes.Network);
            if (r.Outcome == PushSendOutcome.Rejected && (r.IsDeviceUnregistered || r.ErrorCode == PushErrorCodes.InvalidToken))
            {
                NotificationDeviceService.Deactivate(d, NotificationDeviceService.ReasonDeviceNotRegistered, now);
            }
            return (Device: d, Send: r);
        }).ToList();

        var ticketIds = deviceResults
            .Where(x => x.Send.Outcome == PushSendOutcome.Accepted && !string.IsNullOrEmpty(x.Send.ProviderMessageId))
            .Select(x => x.Send.ProviderMessageId!)
            .ToList();
        IReadOnlyDictionary<string, PushReceiptResult> receipts = new Dictionary<string, PushReceiptResult>();
        if (ticketIds.Count > 0)
        {
            if (_receiptDelay > TimeSpan.Zero)
            {
                await Task.Delay(_receiptDelay, cancellationToken);
            }
            try
            {
                receipts = await _push.GetReceiptsAsync(ticketIds, cancellationToken);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                // Makbuz alinamazsa sonuc "Pending" olarak doner.
            }
        }

        foreach (var (device, send) in deviceResults)
        {
            var dto = new CustomerNotificationTestDeviceDto
            {
                DeviceId = device.Id,
                Platform = device.Platform.ToString(),
                DeviceName = device.DeviceName,
                AppVersion = device.AppVersion,
                LastSeenAt = device.LastSeenAt,
                SendOutcome = send.Outcome.ToString(),
                ErrorCode = send.ErrorCode,
                ErrorMessage = send.ErrorMessage,
            };
            if (send.ProviderMessageId is not null && receipts.TryGetValue(send.ProviderMessageId, out var receipt))
            {
                dto.ReceiptStatus = receipt.IsOk ? "Ok" : "Error";
                if (!receipt.IsOk)
                {
                    dto.ErrorCode = receipt.ErrorCode;
                    dto.ErrorMessage = receipt.ErrorMessage;
                    if (receipt.IsDeviceUnregistered)
                    {
                        NotificationDeviceService.Deactivate(device, NotificationDeviceService.ReasonDeviceNotRegistered, now);
                    }
                }
            }
            result.Devices.Add(dto);
        }
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        result.AnyAccepted = result.Devices.Any(d => d.SendOutcome == nameof(PushSendOutcome.Accepted));
        var providerError = result.Devices.FirstOrDefault(d => d.ReceiptStatus == "Error");
        if (result.Devices.Any(d => d.ReceiptStatus == "Ok"))
        {
            result.Status = "Ok";
            result.Message = preferences.PushEnabled
                ? "Test bildirimi telefonuna gönderildi. Birkaç saniye içinde gelmezse telefonun Ayarlar > Bildirimler > MB Fit bölümünü kontrol et."
                : "Test bildirimi gönderildi; ancak uygulamadaki anlık bildirim anahtarın kapalı, bu yüzden hatırlatmalar telefona gelmez. Profil > Bildirimler'den aç.";
        }
        else if (providerError is not null)
        {
            result.Status = "ProviderError";
            result.Message = providerError.ErrorCode == "InvalidCredentials"
                ? "Apple/Google bildirim anahtarı Expo'da tanımlı değil veya geçersiz (InvalidCredentials). iOS için 'eas credentials' ile APNs anahtarı yüklenmeli."
                : $"Bildirim servisi hata döndürdü: {providerError.ErrorCode}.";
        }
        else if (result.AnyAccepted)
        {
            result.Status = "Pending";
            result.Message = "Test bildirimi Expo'ya iletildi, teslim sonucu henüz gelmedi. Birkaç saniye içinde telefonuna düşmeli.";
        }
        else
        {
            result.Status = "Rejected";
            var first = result.Devices.FirstOrDefault();
            result.Message = $"Bildirim gönderilemedi ({first?.ErrorCode ?? "bilinmeyen hata"}). Uygulamayı kapatıp yeniden açarak cihazını tekrar kaydet.";
        }

        if (!preferences.PushEnabled && result.Status != "Ok")
        {
            result.Message += " Ayrıca uygulamadaki anlık bildirim anahtarın kapalı.";
        }
        return result;
    }
}
