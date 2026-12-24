using MerfitCustomerApi.Business.Dtos.Customer.Notifications;

namespace MerfitCustomerApi.Business.Interfaces.Services;

/// <summary>Kullanicinin kendi cihazlarina test bildirimi gondermesi ve push sorunlarini teshis etmesi.</summary>
public interface INotificationTestService
{
    Task<CustomerNotificationTestResultDto> SendTestAsync(long userId, CancellationToken cancellationToken = default);
}
