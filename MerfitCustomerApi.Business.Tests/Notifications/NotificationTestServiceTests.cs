using MerfitCustomerApi.Business.Interfaces.Services;
using MerfitCustomerApi.Business.Services.Notifications;
using MerfitCustomerApi.Domain.Entities;
using MerfitCustomerApi.Domain.Entities.Enums;
using MerfitCustomerApi.Domain.Exceptions;
using Xunit;

namespace MerfitCustomerApi.Business.Tests.Notifications;

public class NotificationTestServiceTests
{
    private static NotificationTestService Service(NotificationTestData data) => new(data.Db.Object, data.Push, data.PreferenceService, TimeSpan.Zero);

    [Fact]
    public async Task WithoutDevice_WritesInboxAndReportsNoDevice()
    {
        var data = new NotificationTestData();
        data.AddUser(1, withDevice: false);

        var result = await Service(data).SendTestAsync(1);

        Assert.Equal("NoDevice", result.Status);
        Assert.Equal(0, result.ActiveDeviceCount);
        Assert.Single(data.Db.Set<Notification>());
        Assert.Empty(data.Push.Sent);
    }

    [Fact]
    public async Task ReportsProviderCredentialError_FromReceipt()
    {
        var data = new NotificationTestData();
        data.AddUser(1);
        data.Push.Receipts["ticket-1"] = new PushReceiptResult(false, "InvalidCredentials", "Could not find APNs credentials");

        var result = await Service(data).SendTestAsync(1);

        Assert.Equal("ProviderError", result.Status);
        Assert.Contains("APNs", result.Message);
        var device = Assert.Single(result.Devices);
        Assert.Equal("InvalidCredentials", device.ErrorCode);
        Assert.True(data.Db.Set<UserDevice>().Single().IsActive);
    }

    [Fact]
    public async Task ReceiptOk_ReportsOk_AndOnlySendsToOwnDevices()
    {
        var data = new NotificationTestData();
        data.AddUser(1);
        data.AddUser(2);
        data.Push.Receipts["ticket-1"] = new PushReceiptResult(true);

        var result = await Service(data).SendTestAsync(1);

        Assert.Equal("Ok", result.Status);
        var sent = Assert.Single(data.Push.Sent);
        Assert.Equal(data.Db.Set<UserDevice>().Single(d => d.UserId == 1).DeviceToken, sent.To);
    }

    [Fact]
    public async Task UnregisteredDevice_IsDeactivated()
    {
        var data = new NotificationTestData();
        data.AddUser(1);
        data.Push.Receipts["ticket-1"] = new PushReceiptResult(false, PushErrorCodes.DeviceNotRegistered);

        var result = await Service(data).SendTestAsync(1);

        Assert.Equal("ProviderError", result.Status);
        Assert.False(data.Db.Set<UserDevice>().Single().IsActive);
    }

    [Fact]
    public async Task SecondTestWithinCooldown_IsRejected()
    {
        var data = new NotificationTestData();
        data.AddUser(1);
        await Service(data).SendTestAsync(1);

        await Assert.ThrowsAsync<TooManyRequestsException>(() => Service(data).SendTestAsync(1));
    }
}
