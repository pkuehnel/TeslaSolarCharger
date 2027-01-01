using Microsoft.Extensions.DependencyInjection;
using Moq;
using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using TeslaSolarCharger.Model.Entities.TeslaSolarCharger;
using TeslaSolarCharger.Server;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Enums;
using TeslaSolarCharger.Shared.Resources;
using Xunit;


namespace TeslaSolarCharger.Tests.Services.Server;

public class SpotPriceService : TestBase
{
    public SpotPriceService(ITestOutputHelper outputHelper)
        : base(outputHelper)
    {
    }

    [Theory]
    [InlineData(4.01, 1761433200, 0,  "{\r\n  \"license_info\": \"asdf\",\r\n  \"unix_seconds\": [\r\n    1761433200,\r\n    1761434100,\r\n    1761435000,\r\n    1761435900,\r\n    1761436800,\r\n    1761437700,\r\n    1761438600,\r\n    1761439500,\r\n    1761440400\r\n  ],\r\n  \"price\": [\r\n    4.01,\r\n    3.76,\r\n    3.75,\r\n    3.27,\r\n    3.99,\r\n    3.33,\r\n    3.04,\r\n    2.4,\r\n    2.89\r\n  ],\r\n  \"unit\": \"EUR / MWh\",\r\n  \"deprecated\": false\r\n}")]
    [InlineData(3.76, 1761434100, 1,  "{\r\n  \"license_info\": \"asdf\",\r\n  \"unix_seconds\": [\r\n    1761433200,\r\n    1761434100,\r\n    1761435000,\r\n    1761435900,\r\n    1761436800,\r\n    1761437700,\r\n    1761438600,\r\n    1761439500,\r\n    1761440400\r\n  ],\r\n  \"price\": [\r\n    4.01,\r\n    3.76,\r\n    3.75,\r\n    3.27,\r\n    3.99,\r\n    3.33,\r\n    3.04,\r\n    2.4,\r\n    2.89\r\n  ],\r\n  \"unit\": \"EUR / MWh\",\r\n  \"deprecated\": false\r\n}")]
    [InlineData(2.89, 1761440400, 8,  "{\r\n  \"license_info\": \"asdf\",\r\n  \"unix_seconds\": [\r\n    1761433200,\r\n    1761434100,\r\n    1761435000,\r\n    1761435900,\r\n    1761436800,\r\n    1761437700,\r\n    1761438600,\r\n    1761439500,\r\n    1761440400\r\n  ],\r\n  \"price\": [\r\n    4.01,\r\n    3.76,\r\n    3.75,\r\n    3.27,\r\n    3.99,\r\n    3.33,\r\n    3.04,\r\n    2.4,\r\n    2.89\r\n  ],\r\n  \"unit\": \"EUR / MWh\",\r\n  \"deprecated\": false\r\n}")]
    public void Can_Generate_PriceFromJson(decimal expectedPrice, long unixTimeStampStart, int index, string json)
    {
        var spotPriceService = Mock.Create<TeslaSolarCharger.Server.Services.SpotPriceService>();
        var spotPrice = spotPriceService.GetPrices(json);
        Assert.NotNull(spotPrice);
        Assert.Equal(expectedPrice, spotPrice.price[index]);
        Assert.Equal(unixTimeStampStart, spotPrice.unix_seconds[index]);
    }

    [Theory]
    [InlineData(true, 0.00401, 1761433200, "{\r\n  \"license_info\": \"asdf\",\r\n  \"unix_seconds\": [\r\n    1761433200,\r\n    1761434100,\r\n    1761435000,\r\n    1761435900,\r\n    1761436800,\r\n    1761437700,\r\n    1761438600,\r\n    1761439500,\r\n    1761440400\r\n  ],\r\n  \"price\": [\r\n    4.01,\r\n    3.76,\r\n    3.75,\r\n    3.27,\r\n    3.99,\r\n    3.33,\r\n    3.04,\r\n    2.4,\r\n    2.89\r\n  ],\r\n  \"unit\": \"EUR / MWh\",\r\n  \"deprecated\": false\r\n}")]
    [InlineData(false, 0.00401, 1761433200, "{\r\n  \"license_info\": \"asdf\",\r\n  \"unix_seconds\": [\r\n    1761433200,\r\n    1761434100,\r\n    1761435000,\r\n    1761435900,\r\n    1761436800,\r\n    1761437700,\r\n    1761438600,\r\n    1761439500,\r\n    1761440400\r\n  ],\r\n  \"price\": [\r\n    4.01,\r\n    3.76,\r\n    3.75,\r\n    3.27,\r\n    3.99,\r\n    3.33,\r\n    3.04,\r\n    2.4,\r\n    2.89\r\n  ],\r\n  \"unit\": \"EUR / MWh\",\r\n  \"deprecated\": false\r\n}")]
    [InlineData(true, 0.00376, 1761434100, "{\r\n  \"license_info\": \"asdf\",\r\n  \"unix_seconds\": [\r\n    1761433200,\r\n    1761434100,\r\n    1761435000,\r\n    1761435900,\r\n    1761436800,\r\n    1761437700,\r\n    1761438600,\r\n    1761439500,\r\n    1761440400\r\n  ],\r\n  \"price\": [\r\n    4.01,\r\n    3.76,\r\n    3.75,\r\n    3.27,\r\n    3.99,\r\n    3.33,\r\n    3.04,\r\n    2.4,\r\n    2.89\r\n  ],\r\n  \"unit\": \"EUR / MWh\",\r\n  \"deprecated\": false\r\n}")]
    [InlineData(false, 0.00376, 1761434100, "{\r\n  \"license_info\": \"asdf\",\r\n  \"unix_seconds\": [\r\n    1761433200,\r\n    1761434100,\r\n    1761435000,\r\n    1761435900,\r\n    1761436800,\r\n    1761437700,\r\n    1761438600,\r\n    1761439500,\r\n    1761440400\r\n  ],\r\n  \"price\": [\r\n    4.01,\r\n    3.76,\r\n    3.75,\r\n    3.27,\r\n    3.99,\r\n    3.33,\r\n    3.04,\r\n    2.4,\r\n    2.89\r\n  ],\r\n  \"unit\": \"EUR / MWh\",\r\n  \"deprecated\": false\r\n}")]
    [InlineData(true, 0.00289, 1761440400, "{\r\n  \"license_info\": \"asdf\",\r\n  \"unix_seconds\": [\r\n    1761433200,\r\n    1761434100,\r\n    1761435000,\r\n    1761435900,\r\n    1761436800,\r\n    1761437700,\r\n    1761438600,\r\n    1761439500,\r\n    1761440400\r\n  ],\r\n  \"price\": [\r\n    4.01,\r\n    3.76,\r\n    3.75,\r\n    3.27,\r\n    3.99,\r\n    3.33,\r\n    3.04,\r\n    2.4,\r\n    2.89\r\n  ],\r\n  \"unit\": \"EUR / MWh\",\r\n  \"deprecated\": false\r\n}")]
    [InlineData(false, 0.00289, 1761440400, "{\r\n  \"license_info\": \"asdf\",\r\n  \"unix_seconds\": [\r\n    1761433200,\r\n    1761434100,\r\n    1761435000,\r\n    1761435900,\r\n    1761436800,\r\n    1761437700,\r\n    1761438600,\r\n    1761439500,\r\n    1761440400\r\n  ],\r\n  \"price\": [\r\n    4.01,\r\n    3.76,\r\n    3.75,\r\n    3.27,\r\n    3.99,\r\n    3.33,\r\n    3.04,\r\n    2.4,\r\n    2.89\r\n  ],\r\n  \"unit\": \"EUR / MWh\",\r\n  \"deprecated\": false\r\n}")]
    public void Can_Generate_SpotPrice_From_AwattarPrice(bool shouldAddTick, decimal expectedPrice, long unixTimeStampStart, string json)
    {
        var spotPriceService = Mock.Create<TeslaSolarCharger.Server.Services.SpotPriceService>();
        var energyChartPrices = spotPriceService.GetPrices(json);
        Assert.NotNull(energyChartPrices);
        var startDate = DateTimeOffset.FromUnixTimeSeconds(1761433200);
        if (shouldAddTick)
        {
            startDate = startDate.AddTicks(1);
        }
        var region = SpotPriceRegion.BE;
        var spotPrices = spotPriceService.GenerateSpotPricesFromEnergyChartPrices(startDate, energyChartPrices, region);
        Assert.NotNull(spotPrices);
        var counter = 0;
        foreach (var spotPrice in spotPrices)
        {
            if (DateTimeOffset.FromUnixTimeSeconds(unixTimeStampStart) == new DateTimeOffset(spotPrice.StartDate, TimeSpan.Zero))
            {
                counter++;
                Assert.Equal(expectedPrice, spotPrice.Price);
            }
        }

        var shouldFindValue = ((!shouldAddTick) || (unixTimeStampStart > 1761433200));
        Assert.Equal(shouldFindValue ? 1 : 0, counter);
    }

    [Fact]
    public void Generates_Awattar_Url_With_DateTimeOffset()
    {
        var currentDate = new DateTimeOffset(2023, 3, 1, 10, 0, 0, TimeSpan.Zero);
        Mock.Mock<IDateTimeProvider>()
            .Setup(d => d.DateTimeOffSetNow())
            .Returns(currentDate);
        Mock.Mock<IConfigurationWrapper>()
            .Setup(c => c.GetAwattarBaseUrl())
            .Returns("https://api.awattar.de/v1/marketdata");

        var startDate = new DateTimeOffset(2025, 10, 25, 23, 0, 0, TimeSpan.Zero);
        var endDate = new DateTimeOffset(2025, 10, 26, 1, 0, 0, TimeSpan.Zero);

        var spotPriceService = Mock.Create<TeslaSolarCharger.Server.Services.SpotPriceService>();
        var url = spotPriceService.GenerateEnergyChartUrl(startDate, endDate, SpotPriceRegion.DE_LU.ToRegionCode());
        Assert.Equal("https://api.energy-charts.info/price?bzn=DE-LU&start=2025-10-25T23%3A00Z&end=2025-10-26T01%3A00Z", url);
    }

    [Fact]
    public async Task UpdateSpotPrices_RequestsEnergyChartsWithDefaultTimeoutClient()
    {
        Context.ChargePrices.Add(new ChargePrice
        {
            ValidSince = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            AddSpotPriceToGridPrice = true,
            SpotPriceRegion = SpotPriceRegion.DE_LU,
        });
        await Context.SaveChangesAsync();
        var handler = new CapturingHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"unix_seconds\":[],\"price\":[],\"unit\":\"EUR / MWh\",\"deprecated\":false}"),
        });
        var httpClientFactory = Mock.Mock<IHttpClientFactory>();
        httpClientFactory.Setup(f => f.CreateClient(StaticConstants.HttpClientNameDefaultTimeout))
            .Returns(() => new HttpClient(handler, disposeHandler: false));

        await Mock.Create<TeslaSolarCharger.Server.Services.SpotPriceService>().UpdateSpotPrices();

        var request = Assert.Single(handler.Requests);
        Assert.StartsWith("https://api.energy-charts.info/price?bzn=DE-LU&", request.Uri.ToString());
        httpClientFactory.Verify(f => f.CreateClient(StaticConstants.HttpClientNameShortTimeout), Times.Never);
    }

    [Fact]
    public void RegisteredHttpClients_HaveExpectedTimeouts()
    {
        using var serviceProvider = new ServiceCollection().AddMyDependencies().BuildServiceProvider();
        var httpClientFactory = serviceProvider.GetRequiredService<IHttpClientFactory>();

        Assert.Equal(TimeSpan.FromSeconds(100), httpClientFactory.CreateClient(StaticConstants.HttpClientNameDefaultTimeout).Timeout);
        Assert.Equal(TimeSpan.FromSeconds(10), httpClientFactory.CreateClient(StaticConstants.HttpClientNameShortTimeout).Timeout);
    }
}
