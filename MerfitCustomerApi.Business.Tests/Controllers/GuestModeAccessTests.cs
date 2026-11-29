using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MerfitCustomerApi.Api.BackgroundJobs;
using MerfitCustomerApi.Api.Controllers;
using MerfitCustomerApi.Business.Common.Pagination;
using MerfitCustomerApi.Business.Dtos.Customer.Campaigns;
using MerfitCustomerApi.Business.Dtos.Customer.Store;
using MerfitCustomerApi.Business.Dtos.Customer.Workouts;
using MerfitCustomerApi.Business.Interfaces.Services;
using MerfitCustomerApi.Domain.Entities;
using MerfitCustomerApi.Domain.Entities.Enums;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace MerfitCustomerApi.Business.Tests.Controllers;

/// <summary>
/// Misafir modu: antrenman katalogu, MB Shop katalogu, yayindaki yorumlar, benzer urunler ve kampanyalar giris yapmadan
/// okunabilir; kisisel veri, sepet, siparis, favori ve yorum yazma gibi uclar ise 401 ile korunmaya devam eder.
/// </summary>
public class GuestModeAccessTests : IClassFixture<WebApplicationFactory<WorkoutsController>>
{
    private readonly WebApplicationFactory<WorkoutsController> _factory;
    private readonly Mock<IWorkoutService> _workouts = new();
    private readonly Mock<IStoreCatalogService> _catalog = new();
    private readonly Mock<IStoreReviewService> _reviews = new();
    private readonly Mock<IStoreRecommendationService> _recommendations = new();
    private readonly Mock<ICampaignService> _campaigns = new();

    public GuestModeAccessTests(WebApplicationFactory<WorkoutsController> factory)
    {
        _workouts.Setup(s => s.GetWorkoutsAsync(It.IsAny<long>(), It.IsAny<CustomerWorkoutListRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(PagedResult<CustomerWorkoutListItemDto>.Create(Array.Empty<CustomerWorkoutListItemDto>(), 1, 20, 0));
        _workouts.Setup(s => s.GetWorkoutDetailAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CustomerWorkoutDetailDto { Id = 1, Title = "Tam Vücut" });
        _catalog.Setup(s => s.GetCategoriesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<StoreCategoryDto>());
        _catalog.Setup(s => s.GetCampaignsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<StoreCampaignDto>());
        _catalog.Setup(s => s.GetBrandsAsync(It.IsAny<long?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new List<string>());
        _catalog.Setup(s => s.GetProductsAsync(It.IsAny<StoreProductQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(PagedResult<StoreProductListItemDto>.Create(Array.Empty<StoreProductListItemDto>(), 1, 20, 0));
        _catalog.Setup(s => s.GetProductAsync(It.IsAny<long>(), It.IsAny<CancellationToken>())).ReturnsAsync(new StoreProductDetailDto());
        _reviews.Setup(s => s.GetSummaryAsync(It.IsAny<long>(), It.IsAny<long>(), It.IsAny<CancellationToken>())).ReturnsAsync(new StoreReviewSummaryDto());
        _reviews.Setup(s => s.GetListAsync(It.IsAny<long>(), It.IsAny<long>(), It.IsAny<StoreReviewQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(PagedResult<StoreReviewDto>.Create(Array.Empty<StoreReviewDto>(), 1, 10, 0));
        _recommendations.Setup(s => s.GetForProductAsync(It.IsAny<long>(), It.IsAny<long>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StoreProductRecommendationsDto());
        _campaigns.Setup(s => s.GetActiveAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<CustomerCampaignListItemDto>());
        _campaigns.Setup(s => s.GetByIdAsync(It.IsAny<long>(), It.IsAny<CancellationToken>())).ReturnsAsync(new CustomerCampaignDetailDto());

        _factory = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.Remove(services.Single(d => d.ImplementationType == typeof(PersonalizationBackgroundWorker)));
            services.Remove(services.Single(d => d.ImplementationType == typeof(NotificationBackgroundWorker)));
            services.AddScoped(_ => _workouts.Object);
            services.AddScoped(_ => _catalog.Object);
            services.AddScoped(_ => _reviews.Object);
            services.AddScoped(_ => _recommendations.Object);
            services.AddScoped(_ => _campaigns.Object);
        }));
    }

    private HttpClient CreateClient(long? userId)
    {
        var client = _factory.CreateClient();
        if (userId is not null)
        {
            using var scope = _factory.Services.CreateScope();
            var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
            var (token, _) = tokenService.GenerateAccessToken(new ApplicationUser { Id = userId.Value, Email = "u@test.local", Role = UserRole.User });
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        return client;
    }

    [Theory]
    [InlineData("/api/workouts")]
    [InlineData("/api/workouts/1")]
    [InlineData("/api/store/categories")]
    [InlineData("/api/store/campaigns")]
    [InlineData("/api/store/brands")]
    [InlineData("/api/store/products?q=protein")]
    [InlineData("/api/store/products/1")]
    [InlineData("/api/store/products/1/reviews/summary")]
    [InlineData("/api/store/products/1/reviews")]
    [InlineData("/api/store/products/1/recommendations")]
    [InlineData("/api/campaigns")]
    [InlineData("/api/campaigns/1")]
    public async Task PublicContent_IsReadableWithoutSignIn(string url)
    {
        var response = await CreateClient(null).GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/dashboard")]
    [InlineData("GET", "/api/my-plan/today")]
    [InlineData("GET", "/api/profile")]
    [InlineData("GET", "/api/progress")]
    [InlineData("POST", "/api/workout-sessions")]
    [InlineData("GET", "/api/store/products/1/reviews/mine")]
    [InlineData("POST", "/api/store/products/1/reviews")]
    [InlineData("PUT", "/api/store/reviews/1/vote")]
    [InlineData("POST", "/api/store/reviews/1/reports")]
    [InlineData("GET", "/api/store/cart")]
    [InlineData("POST", "/api/store/cart/items")]
    [InlineData("GET", "/api/store/favorites")]
    [InlineData("POST", "/api/store/orders")]
    [InlineData("GET", "/api/store/orders")]
    public async Task MemberOnlyEndpoints_StillRequireSignIn(string method, string url)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), url) { Content = method == "GET" ? null : JsonContent.Create(new { }) };
        var response = await CreateClient(null).SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GuestWorkoutList_IgnoresPersonalizedFlag()
    {
        var response = await CreateClient(null).GetAsync("/api/workouts?personalized=true");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        _workouts.Verify(s => s.GetWorkoutsAsync(0, It.Is<CustomerWorkoutListRequest>(r => r.Personalized == false), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SignedInWorkoutList_KeepsPersonalizationForJwtUser()
    {
        var response = await CreateClient(42).GetAsync("/api/workouts?personalized=true");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        _workouts.Verify(s => s.GetWorkoutsAsync(42, It.Is<CustomerWorkoutListRequest>(r => r.Personalized == true), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GuestReviewList_UsesAnonymousViewer_SignedInUsesJwtUser()
    {
        Assert.Equal(HttpStatusCode.OK, (await CreateClient(null).GetAsync("/api/store/products/5/reviews")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await CreateClient(7).GetAsync("/api/store/products/5/reviews")).StatusCode);

        _reviews.Verify(s => s.GetListAsync(0, 5, It.IsAny<StoreReviewQuery>(), It.IsAny<CancellationToken>()), Times.Once);
        _reviews.Verify(s => s.GetListAsync(7, 5, It.IsAny<StoreReviewQuery>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GuestRecommendations_AreNotPersonalized()
    {
        var response = await CreateClient(null).GetAsync("/api/store/products/3/recommendations");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        _recommendations.Verify(s => s.GetForProductAsync(0, 3, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
