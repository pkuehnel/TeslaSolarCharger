using System.Threading.Tasks;
using Moq;
using TeslaSolarCharger.Server.Controllers;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos.BaseConfiguration;
using TeslaSolarCharger.Shared.Dtos.ChargingStation;
using Xunit;

namespace TeslaSolarCharger.Tests.Services.Server.Ocpp;

/// <summary>
/// The validation can only name the charging station that requires a longer time between power changes if the loaded
/// configuration carries it.
/// </summary>
public class BaseConfigurationSlowestChargingStationTests : TestBase
{
    public BaseConfigurationSlowestChargingStationTests(ITestOutputHelper outputHelper)
        : base(outputHelper)
    {
    }

    [Fact]
    public async Task TheLoadedConfigurationCarriesTheSlowestChargingStation()
    {
        Mock.Mock<IConfigurationWrapper>().Setup(w => w.GetBaseConfigurationAsync())
            .ReturnsAsync(new DtoBaseConfiguration { SkipPowerChangesOnLastAdjustmentNewerThanSeconds = 25, });
        var slowest = new DtoSlowestChargingStation("EH000001", 15);
        Mock.Mock<IOcppChargingStationConfigurationService>().Setup(s => s.GetSlowestChargingStation()).ReturnsAsync(slowest);
        var controller = Mock.Create<BaseConfigurationController>();

        var configuration = await controller.GetBaseConfiguration();

        Assert.Equal(slowest, configuration.SlowestChargingStation);
        Assert.Equal(25, configuration.SkipPowerChangesOnLastAdjustmentNewerThanSeconds);
    }
}
