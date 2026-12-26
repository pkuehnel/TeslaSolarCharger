using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Moq;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos.ChargingStation;
using TeslaSolarCharger.Shared.Dtos.Home;
using Xunit;

namespace TeslaSolarCharger.Tests.Services.Server.ChargingServiceV2;

/// <summary>
/// The global minimum time between power changes is raised to 3 times the meter value interval of the slowest managed
/// OCPP charging station, for all load points.
/// </summary>
public class SkipPowerChangesMeterValueSampleIntervalTests : TestBase
{
    public SkipPowerChangesMeterValueSampleIntervalTests(ITestOutputHelper outputHelper)
        : base(outputHelper)
    {
    }

    [Theory]
    [InlineData(25, null, 25)]
    [InlineData(10, null, 10)]
    [InlineData(10, 5, 15)]
    [InlineData(25, 10, 30)]
    [InlineData(25, 60, 180)]
    [InlineData(300, 60, 300)]
    public async Task TheConfiguredIntervalIsRaisedForTheSlowestStation(int configuredSeconds, int? slowestInterval, int expectedSeconds)
    {
        Mock.Mock<IConfigurationWrapper>().Setup(c => c.SkipPowerChangesOnLastAdjustmentNewerThan()).Returns(TimeSpan.FromSeconds(configuredSeconds));
        Mock.Mock<IOcppChargingStationConfigurationService>().Setup(s => s.GetSlowestChargingStation())
            .ReturnsAsync(slowestInterval == null ? null : new DtoSlowestChargingStation("EH000001", slowestInterval.Value));
        var service = Mock.Create<TeslaSolarCharger.Server.Services.ChargingServiceV2>();

        var result = await service.GetSkipPowerChangesInterval();

        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), result);
    }

    [Fact]
    public void EveryLoadPointIsCheckedWithTheGivenInterval()
    {
        var car = new DtoLoadPointWithCurrentChargingValues { CarId = 7, };
        var connector = new DtoLoadPointWithCurrentChargingValues { ChargingConnectorId = 1, };
        var powerCalculation = Mock.Mock<IPowerToControlCalculationService>();
        var service = Mock.Create<TeslaSolarCharger.Server.Services.ChargingServiceV2>();
        var interval = TimeSpan.FromSeconds(180);

        var result = service.ShouldSkipPowerUpdatesDueToTooRecentAmpChangesOrPlugin(
            new List<DtoLoadPointWithCurrentChargingValues> { car, connector, }, CurrentFakeDate, interval);

        Assert.False(result);
        //A Tesla is held back as well: the cycle is skipped as a whole.
        powerCalculation.Verify(p => p.HasTooLateChanges(car, CurrentFakeDate - interval, CurrentFakeDate - 2 * interval), Times.Once);
        powerCalculation.Verify(p => p.HasTooLateChanges(connector, CurrentFakeDate - interval, CurrentFakeDate - 2 * interval), Times.Once);
    }
}
