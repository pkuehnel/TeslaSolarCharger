using Autofac;
using System;
using System.Collections.Generic;
using System.Linq;
using Moq;
using TeslaSolarCharger.Server.Dtos.ChargingServiceV2;
using TeslaSolarCharger.Server.Helper.Contracts;
using TeslaSolarCharger.Shared.Dtos.Home;
using TeslaSolarCharger.Shared.Dtos.Settings;
using TeslaSolarCharger.Shared.Localization;
using TeslaSolarCharger.Server.Services;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Contracts;
using TeslaSolarCharger.Server.Services.SolarValueGathering.ValueRefresh.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos.Contracts;
using TeslaSolarCharger.Shared.Enums;
using TeslaSolarCharger.Tests.Helper;
using Xunit;

namespace TeslaSolarCharger.Tests.Services.Server;

/// <summary>
/// When the solar values count as too old ("Solar values are not available" is shown and surplus charging stops): they were not updated for three runs while at least
/// one device is configured.
/// </summary>
public class SolarValuesTooOldTests : TestBase
{
    private static readonly TimeSpan PvValueJobInterval = TimeSpan.FromSeconds(10);

    public SolarValuesTooOldTests(ITestOutputHelper outputHelper) : base(outputHelper)
    {
        Mock.Mock<IConfigurationWrapper>().Setup(c => c.PvValueJobUpdateIntervall()).Returns(PvValueJobInterval);
        Mock.Mock<IDateTimeProvider>().Setup(d => d.DateTimeOffSetUtcNow()).Returns(CurrentFakeDate);
    }

    private TeslaSolarCharger.Server.Services.PowerToControlCalculationService CreateService(params IGenericValue<decimal>[] devices) =>
        Mock.Create<TeslaSolarCharger.Server.Services.PowerToControlCalculationService>(
        new TypedParameter(typeof(IGenericValueService),
            GenericValueTestDevices.Registry(GenericValueTestDevices.HandlingService(devices))));

    private IGenericValue<decimal> Device(ConfigurationType configurationType) =>
        GenericValueTestDevices.Device(configurationType, CurrentFakeDate);

    [Theory]
    [InlineData(ConfigurationType.TemplateValue)]
    [InlineData(ConfigurationType.RestSolarValue)]
    [InlineData(ConfigurationType.ModbusSolarValue)]
    [InlineData(ConfigurationType.MqttSolarValue)]
    public void OldValuesOfAnyConfiguredDeviceAreReported(ConfigurationType configurationType)
    {
        var service = CreateService(Device(configurationType));

        Assert.True(service.AreSolarValuesTooOld(TimeSpan.FromSeconds(31)));
    }

    [Theory]
    [InlineData(29, false)]
    //Exactly three runs is not too old yet.
    [InlineData(30, false)]
    [InlineData(31, true)]
    public void ValuesAreTooOldAfterThreeRuns(int ageSeconds, bool expectedTooOld)
    {
        var service = CreateService(Device(ConfigurationType.TemplateValue));

        Assert.Equal(expectedTooOld, service.AreSolarValuesTooOld(TimeSpan.FromSeconds(ageSeconds)));
    }

    [Fact]
    public void WithoutAnyDeviceNothingIsReported()
    {
        var service = CreateService();

        Assert.False(service.AreSolarValuesTooOld(TimeSpan.FromDays(1)));
    }

    [Fact]
    public void TheFakeDeviceAloneIsNoConfiguredDevice()
    {
        var service = CreateService(Device(ConfigurationType.FakeSolarValue));

        Assert.False(service.AreSolarValuesTooOld(TimeSpan.FromDays(1)));
    }

    #region CalculatePowerToControl with stale values

    private const int CarId = 1;
    private const int ChargingPower = 9_474;

    /// <summary>
    /// The situation from the field: a car charging at <see cref="ChargingPower"/>, its last current change after the
    /// last solar value update, and grid power plus home battery values that are still set from that last update.
    /// </summary>
    private List<DtoLoadPointWithCurrentChargingValues> SetupChargingCar(TimeSpan pvValueAge)
    {
        var lastPvValueUpdate = CurrentFakeDate - pvValueAge;
        var car = new DtoCar { Id = CarId, };
        car.LastSetAmp.Update(lastPvValueUpdate.AddSeconds(1), 14);
        var settingsMock = Mock.Mock<ISettings>();
        settingsMock.Setup(s => s.Cars).Returns(new List<DtoCar> { car, });
        settingsMock.Setup(s => s.LastPvValueUpdate).Returns(lastPvValueUpdate);
        settingsMock.Setup(s => s.Overage).Returns(-200);
        Mock.Mock<IConfigurationWrapper>().Setup(c => c.PowerBuffer()).Returns(0);
        return new List<DtoLoadPointWithCurrentChargingValues>
        {
            new() { CarId = CarId, ChargingPower = ChargingPower, },
        };
    }

    [Fact]
    public void TooOldValuesGiveNoPowerToControlInsteadOfTheCurrentChargingPower()
    {
        var loadPoints = SetupChargingCar(TimeSpan.FromHours(3));
        var service = CreateService(Device(ConfigurationType.RestSolarValue));

        var result = service.CalculatePowerToControl(loadPoints);

        Assert.Equal(0, result);
        Mock.Mock<INotChargingWithExpectedPowerReasonHelper>().Verify(h => h.AddGenericReason(
            It.Is<NotChargingWithExpectedPowerReasonTemplate>(r => r.LocalizationKey == TranslationKeys.NotChargingReasonSolarValuesTooOld)), Times.Once);
    }

    [Fact]
    public void TooOldValuesGiveNoPowerToControlAlsoWithoutRecentCurrentChange()
    {
        _ = SetupChargingCar(TimeSpan.FromHours(3));
        //Stale grid power that would otherwise be handed out as surplus.
        Mock.Mock<ISettings>().Setup(s => s.Overage).Returns(5_000);
        var service = CreateService(Device(ConfigurationType.RestSolarValue));

        var result = service.CalculatePowerToControl(new List<DtoLoadPointWithCurrentChargingValues>());

        Assert.Equal(0, result);
    }

    [Theory]
    //Within three runs the values may simply predate the last current change: keep the current charging power.
    [InlineData(5)]
    [InlineData(30)]
    public void ValuesOlderThanTheLastCurrentChangeButNotTooOldKeepTheCurrentChargingPower(int ageSeconds)
    {
        var loadPoints = SetupChargingCar(TimeSpan.FromSeconds(ageSeconds));
        var service = CreateService(Device(ConfigurationType.RestSolarValue));

        var result = service.CalculatePowerToControl(loadPoints);

        Assert.Equal(ChargingPower, result);
    }

    [Fact]
    public void JustTooOldValuesGiveNoPowerToControl()
    {
        var loadPoints = SetupChargingCar(TimeSpan.FromSeconds(31));
        var service = CreateService(Device(ConfigurationType.RestSolarValue));

        var result = service.CalculatePowerToControl(loadPoints);

        Assert.Equal(0, result);
    }

    [Fact]
    public void WithoutAConfiguredDeviceOldValuesKeepTheCurrentChargingPower()
    {
        var loadPoints = SetupChargingCar(TimeSpan.FromHours(3));
        var service = CreateService(Device(ConfigurationType.FakeSolarValue));

        var result = service.CalculatePowerToControl(loadPoints);

        Assert.Equal(ChargingPower, result);
    }

    [Fact]
    public void FreshValuesAreUsedNormally()
    {
        var loadPoints = SetupChargingCar(TimeSpan.Zero);
        //The current change happened before the fresh values.
        Mock.Mock<ISettings>().Setup(s => s.LastPvValueUpdate).Returns(CurrentFakeDate.AddSeconds(2));
        var service = CreateService(Device(ConfigurationType.RestSolarValue));

        var result = service.CalculatePowerToControl(loadPoints);

        Assert.Equal(-200 + ChargingPower, result);
    }

    #endregion
}
