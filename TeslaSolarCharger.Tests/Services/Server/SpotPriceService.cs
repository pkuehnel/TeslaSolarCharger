using Microsoft.Extensions.DependencyInjection;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using TeslaSolarCharger.Model.Contracts;
using TeslaSolarCharger.Model.Entities.TeslaSolarCharger;
using TeslaSolarCharger.Server;
using TeslaSolarCharger.Server.Dtos;
using TeslaSolarCharger.Server.Dtos.Solar4CarBackend;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Enums;
using TeslaSolarCharger.Shared.Resources;
using Xunit;


namespace TeslaSolarCharger.Tests.Services.Server;

public class SpotPriceService : TestBase
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid InstallationId = Guid.Parse("8f1c2a4e-6b0d-4c3e-9a7f-1234567890ab");
    private readonly List<(string? AccessToken, string Url, TimeSpan Timeout)> _backendRequests = [];

    public SpotPriceService(ITestOutputHelper outputHelper)
        : base(outputHelper)
    {
        Mock.Mock<IDateTimeProvider>().Setup(d => d.DateTimeOffSetUtcNow()).Returns(Now);
        Mock.Mock<ITscConfigurationService>().Setup(c => c.GetInstallationId()).ReturnsAsync(InstallationId);
        var serviceProvider = new Mock<IServiceProvider>();
        serviceProvider.Setup(p => p.GetService(typeof(ITeslaSolarChargerContext))).Returns(Context);
        var scope = new Mock<IServiceScope>();
        scope.Setup(s => s.ServiceProvider).Returns(serviceProvider.Object);
        Mock.Mock<IServiceScopeFactory>().Setup(f => f.CreateScope()).Returns(scope.Object);
    }

    [Fact]
    public void GenerateBackendRequestUrlPart_UsesUtcTimesRegionNameAndInstallationId()
    {
        var spotPriceService = Mock.Create<TeslaSolarCharger.Server.Services.SpotPriceService>();

        var url = spotPriceService.GenerateBackendRequestUrlPart(new DateTimeOffset(2025, 10, 26, 1, 0, 0, TimeSpan.FromHours(2)),
            new DateTimeOffset(2025, 10, 26, 1, 0, 0, TimeSpan.Zero), SpotPriceRegion.DE_LU, InstallationId);

        Assert.Equal("SpotPrice/GetPrices?from=2025-10-25T23%3A00%3A00Z&to=2025-10-26T01%3A00%3A00Z&region=DE_LU&installationId=8f1c2a4e-6b0d-4c3e-9a7f-1234567890ab", url);
    }

    [Fact]
    public void BackendResponse_IsReadAsEuroPerKwhWithUtcStart()
    {
        // Shape as returned by the backend (Newtonsoft, camel case, region as number).
        const string json = "[{\"validFrom\":\"2026-12-31T00:00:00+00:00\",\"validTo\":\"2026-12-31T00:15:00+00:00\",\"price\":0.1057,\"spotPriceRegion\":0}]";

        var price = Assert.Single(Newtonsoft.Json.JsonConvert.DeserializeObject<List<DtoSpotPrice>>(json)!);

        Assert.Equal(new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero), price.ValidFrom);
        Assert.Equal(0.1057m, price.Price);
    }

    [Fact]
    public async Task UpdateSpotPrices_RequestsWholeRangeFromNewestStoredPrice_AndStoresOnlyNewerPrices()
    {
        await AddChargePrice(SpotPriceRegion.DE_LU);
        var newestStored = new DateTime(2026, 12, 31, 22, 45, 0, DateTimeKind.Utc);
        Context.SpotPrices.Add(new SpotPrice { StartDate = newestStored, Price = 0.1m, SpotPriceRegion = SpotPriceRegion.DE_LU, });
        await Context.SaveChangesAsync();
        SetupBackend(_ => Prices(newestStored, 0.1m, 0.2m, 0.3m));

        await Mock.Create<TeslaSolarCharger.Server.Services.SpotPriceService>().UpdateSpotPrices();

        var request = Assert.Single(_backendRequests);
        Assert.Equal("SpotPrice/GetPrices?from=2026-12-31T22%3A45%3A00Z&to=2027-01-03T12%3A00%3A00Z&region=DE_LU&installationId=8f1c2a4e-6b0d-4c3e-9a7f-1234567890ab", request.Url);
        Assert.Equal(TimeSpan.FromSeconds(100), request.Timeout);
        Assert.Equal(
            [(newestStored, 0.1m), (newestStored.AddMinutes(15), 0.2m), (newestStored.AddMinutes(30), 0.3m)],
            Context.SpotPrices.OrderBy(p => p.StartDate).Select(p => new { p.StartDate, p.Price }).AsEnumerable().Select(p => (p.StartDate, p.Price)));
    }

    [Fact]
    public async Task UpdateSpotPrices_WithoutStoredPrices_RequestsSinceFirstChargePriceTimeStamp_WithBackendToken()
    {
        await AddChargePrice(SpotPriceRegion.AT);
        Context.BackendTokens.Add(new BackendToken("access-token", "refresh-token"));
        await Context.SaveChangesAsync();
        SetupBackend(_ => Prices(new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc), 0.1m, 0.2m));

        await Mock.Create<TeslaSolarCharger.Server.Services.SpotPriceService>().UpdateSpotPrices();

        var request = Assert.Single(_backendRequests);
        Assert.Equal("access-token", request.AccessToken);
        Assert.StartsWith("SpotPrice/GetPrices?from=2020-01-01T00%3A00%3A00Z&", request.Url);
        // As before with energy-charts, prices are stored after the start of the requested range.
        var storedPrice = Assert.Single(Context.SpotPrices);
        Assert.Equal(new DateTime(2020, 1, 1, 0, 15, 0, DateTimeKind.Utc), storedPrice.StartDate);
        Assert.Equal(SpotPriceRegion.AT, storedPrice.SpotPriceRegion);
    }

    [Fact]
    public async Task UpdateSpotPrices_WithoutBackendToken_RequestsAnonymously()
    {
        await AddChargePrice(SpotPriceRegion.AT);
        SetupBackend(_ => new Result<List<DtoSpotPrice>>([], null, null));

        await Mock.Create<TeslaSolarCharger.Server.Services.SpotPriceService>().UpdateSpotPrices();

        Assert.Null(Assert.Single(_backendRequests).AccessToken);
        Assert.Empty(Context.SpotPrices);
    }

    [Fact]
    public async Task UpdateSpotPrices_FailingRegion_DoesNotBlockOtherRegions()
    {
        await AddChargePrice(SpotPriceRegion.DE_LU);
        await AddChargePrice(SpotPriceRegion.AT);
        SetupBackend(url => url.Contains("region=DE_LU&")
            ? new Result<List<DtoSpotPrice>>(null, "backend not reachable", null)
            : Prices(new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc), 0.1m, 0.2m));

        await Mock.Create<TeslaSolarCharger.Server.Services.SpotPriceService>().UpdateSpotPrices();

        Assert.Equal(2, _backendRequests.Count);
        Assert.All(Context.SpotPrices, p => Assert.Equal(SpotPriceRegion.AT, p.SpotPriceRegion));
        Assert.Equal(2, Context.SpotPrices.Count());
    }

    [Fact]
    public async Task UpdateSpotPrices_IgnoresChargePricesWithoutSpotPrice()
    {
        Context.ChargePrices.Add(new ChargePrice
        {
            ValidSince = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            AddSpotPriceToGridPrice = false,
            SpotPriceRegion = SpotPriceRegion.DE_LU,
        });
        await Context.SaveChangesAsync();
        SetupBackend(_ => new Result<List<DtoSpotPrice>>([], null, null));

        await Mock.Create<TeslaSolarCharger.Server.Services.SpotPriceService>().UpdateSpotPrices();

        Assert.Empty(_backendRequests);
    }

    [Fact]
    public void RegisteredHttpClients_HaveExpectedTimeouts()
    {
        using var serviceProvider = new ServiceCollection().AddMyDependencies().BuildServiceProvider();
        var httpClientFactory = serviceProvider.GetRequiredService<IHttpClientFactory>();

        Assert.Equal(TimeSpan.FromSeconds(100), httpClientFactory.CreateClient(StaticConstants.HttpClientNameDefaultTimeout).Timeout);
        Assert.Equal(TimeSpan.FromSeconds(10), httpClientFactory.CreateClient(StaticConstants.HttpClientNameShortTimeout).Timeout);
    }

    private async Task AddChargePrice(SpotPriceRegion region)
    {
        Context.ChargePrices.Add(new ChargePrice
        {
            ValidSince = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            AddSpotPriceToGridPrice = true,
            SpotPriceRegion = region,
        });
        await Context.SaveChangesAsync();
    }

    private void SetupBackend(Func<string, Result<List<DtoSpotPrice>>> responder)
    {
        Mock.Mock<IBackendApiService>()
            .Setup(b => b.SendRequestToBackend<List<DtoSpotPrice>>(HttpMethod.Get, It.IsAny<string?>(), It.IsAny<string>(), null, It.IsAny<TimeSpan>()))
            .ReturnsAsync((HttpMethod _, string? accessToken, string url, object? _, TimeSpan timeout) =>
            {
                _backendRequests.Add((accessToken, url, timeout));
                return responder(url);
            });
    }

    private static Result<List<DtoSpotPrice>> Prices(DateTime firstStart, params decimal[] prices) =>
        new(prices.Select((price, index) => new DtoSpotPrice
        {
            ValidFrom = new DateTimeOffset(firstStart.AddMinutes(15 * index), TimeSpan.Zero),
            Price = price,
        }).ToList(), null, null);
}
