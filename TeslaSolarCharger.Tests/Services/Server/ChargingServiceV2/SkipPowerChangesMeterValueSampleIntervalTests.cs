using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Moq;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos.Contracts;
using TeslaSolarCharger.Shared.Dtos.Home;
using TeslaSolarCharger.Shared.Dtos.Settings;
using Xunit;

namespace TeslaSolarCharger.Tests.Services.Server.ChargingServiceV2;

/// <summary>
/// A charging station that only sends meter values every n seconds shows the effect of a power change that late, so
/// the next power change has to wait at least 3.5 x n. Stations with the default five seconds keep the configured
/// interval exactly.
/// </summary>
public class SkipPowerChangesMeterValueSampleIntervalTests : TestBase
{
    public SkipPowerChangesMeterValueSampleIntervalTests(ITestOutputHelper outputHelper)
        : base(outputHelper)
    {
    }

    [Theory]
    [InlineData(25, null, 25)]
    [InlineData(25, 5, 25)]
    //Five seconds would mean a minimum of 17.5 s; a user who configured less keeps it, as before.
    [InlineData(10, 5, 10)]
    [InlineData(0, 5, 0)]
    [InlineData(25, 10, 35)]
    [InlineData(25, 15, 52.5)]
    [InlineData(25, 60, 210)]
    //A configured interval that is already longer wins.
    [InlineData(300, 60, 300)]
    [InlineData(0, 10, 35)]
    public void TheIntervalIsAtLeastThreeAndAHalfMeterValueIntervals(double configuredSeconds, int? meterValueSampleIntervalSeconds,
        double expectedSeconds)
    {
        var result = TeslaSolarCharger.Server.Services.ChargingServiceV2.GetSkipPowerChangesInterval(
            TimeSpan.FromSeconds(configuredSeconds), meterValueSampleIntervalSeconds);

        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), result);
    }

    [Fact]
    public void EachLoadPointIsCheckedWithItsOwnInterval()
    {
        var configured = TimeSpan.FromSeconds(25);
        Mock.Mock<IConfigurationWrapper>().Setup(c => c.SkipPowerChangesOnLastAdjustmentNewerThan()).Returns(configured);
        var connectorStates = new ConcurrentDictionary<int, DtoOcppConnectorState>
        {
            [1] = new() { MeterValueSampleIntervalSeconds = 5, },
            [2] = new() { MeterValueSampleIntervalSeconds = 20, },
        };
        Mock.Mock<ISettings>().Setup(s => s.OcppConnectorStates).Returns(connectorStates);
        var car = new DtoLoadPointWithCurrentChargingValues { CarId = 7, };
        var fastStation = new DtoLoadPointWithCurrentChargingValues { ChargingConnectorId = 1, };
        var slowStation = new DtoLoadPointWithCurrentChargingValues { ChargingConnectorId = 2, };
        //A connector without state (not connected) falls back to the configured interval.
        var disconnectedStation = new DtoLoadPointWithCurrentChargingValues { ChargingConnectorId = 3, };
        var powerCalculation = Mock.Mock<IPowerToControlCalculationService>();
        var service = Mock.Create<TeslaSolarCharger.Server.Services.ChargingServiceV2>();

        var result = service.ShouldSkipPowerUpdatesDueToTooRecentAmpChangesOrPlugin(
            new List<DtoLoadPointWithCurrentChargingValues> { car, fastStation, slowStation, disconnectedStation, }, CurrentFakeDate);

        Assert.False(result);
        var slow = TimeSpan.FromSeconds(70);
        powerCalculation.Verify(p => p.HasTooLateChanges(car, CurrentFakeDate - configured, CurrentFakeDate - 2 * configured), Times.Once);
        powerCalculation.Verify(p => p.HasTooLateChanges(fastStation, CurrentFakeDate - configured, CurrentFakeDate - 2 * configured), Times.Once);
        powerCalculation.Verify(p => p.HasTooLateChanges(slowStation, CurrentFakeDate - slow, CurrentFakeDate - 2 * slow), Times.Once);
        powerCalculation.Verify(p => p.HasTooLateChanges(disconnectedStation, CurrentFakeDate - configured, CurrentFakeDate - 2 * configured), Times.Once);
    }

    [Fact]
    public void ARecentChangeOnASlowStationSkipsTheCycle()
    {
        Mock.Mock<IConfigurationWrapper>().Setup(c => c.SkipPowerChangesOnLastAdjustmentNewerThan()).Returns(TimeSpan.FromSeconds(25));
        Mock.Mock<ISettings>().Setup(s => s.OcppConnectorStates).Returns(new ConcurrentDictionary<int, DtoOcppConnectorState>
        {
            [2] = new() { MeterValueSampleIntervalSeconds = 20, },
        });
        var slowStation = new DtoLoadPointWithCurrentChargingValues { ChargingConnectorId = 2, };
        var slow = TimeSpan.FromSeconds(70);
        Mock.Mock<IPowerToControlCalculationService>()
            .Setup(p => p.HasTooLateChanges(slowStation, CurrentFakeDate - slow, CurrentFakeDate - 2 * slow))
            .Returns(true);
        var service = Mock.Create<TeslaSolarCharger.Server.Services.ChargingServiceV2>();

        var result = service.ShouldSkipPowerUpdatesDueToTooRecentAmpChangesOrPlugin(
            new List<DtoLoadPointWithCurrentChargingValues> { slowStation, }, CurrentFakeDate);

        Assert.True(result);
    }
}
