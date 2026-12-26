using System;
using System.Linq;
using FluentValidation.TestHelper;
using Newtonsoft.Json;
using TeslaSolarCharger.Shared.Dtos.BaseConfiguration;
using TeslaSolarCharger.Shared.Dtos.ChargingStation;
using TeslaSolarCharger.Shared.Helper;
using Xunit;

namespace TeslaSolarCharger.Tests.Services.Shared;

/// <summary>
/// An OCPP charging station reports a power change only with its next meter value, so the global minimum time between
/// power changes has to be at least 3 times the MeterValueSampleInterval of the slowest managed charging station - also
/// for the default of five seconds.
/// </summary>
public class OcppMeterValueIntervalTests
{
    [Theory]
    //No managed OCPP charging station.
    [InlineData(null, null)]
    //Also the default interval of five seconds requires 15 s.
    [InlineData(5, 15)]
    [InlineData(10, 30)]
    [InlineData(15, 45)]
    [InlineData(60, 180)]
    [InlineData(300, 900)]
    public void TheMinimumIsThreeMeterValueIntervals(int? interval, int? expectedMinimum)
    {
        Assert.Equal(expectedMinimum, OcppMeterValueIntervalHelper.MinimumSkipPowerChangesSeconds(interval));
    }

    [Theory]
    [InlineData(25, null, 25)]
    [InlineData(0, null, 0)]
    [InlineData(10, 5, 15)]
    [InlineData(25, 5, 25)]
    [InlineData(25, 10, 30)]
    [InlineData(35, 10, 35)]
    [InlineData(300, 60, 300)]
    [InlineData(25, 60, 180)]
    public void TheEffectiveIntervalIsTheLargerOne(int configured, int? slowestInterval, int expected)
    {
        Assert.Equal(expected, OcppMeterValueIntervalHelper.EffectiveSkipPowerChangesSeconds(configured, slowestInterval));
    }

    private static DtoBaseConfiguration Configuration(int skipPowerChanges, int? slowestInterval, int minutesUntilSwitch = 5)
        => new()
        {
            SkipPowerChangesOnLastAdjustmentNewerThanSeconds = skipPowerChanges,
            MinutesUntilSwitchOn = minutesUntilSwitch,
            MinutesUntilSwitchOff = minutesUntilSwitch,
            SlowestChargingStation = slowestInterval == null ? null : new DtoSlowestChargingStation("EH000001", slowestInterval.Value),
        };

    [Fact]
    public void AnIntervalBelowTheMinimumOfTheSlowestStationIsInvalid()
    {
        var result = new BaseConfigurationValidator().TestValidate(Configuration(25, 15));

        var error = Assert.Single(result.Errors, e => e.PropertyName == nameof(DtoBaseConfiguration.SkipPowerChangesOnLastAdjustmentNewerThanSeconds));
        //The user has to know which station is too slow and what to enter.
        Assert.Contains("EH000001", error.ErrorMessage);
        Assert.Contains("every 15 s", error.ErrorMessage);
        Assert.Contains("at least 3 x 15 s = 45 s", error.ErrorMessage);
    }

    [Fact]
    public void WithOcppChargingStationsTheIntervalIsAtLeastFifteenSeconds()
    {
        var result = new BaseConfigurationValidator().TestValidate(Configuration(10, 5));

        result.ShouldHaveValidationErrorFor(x => x.SkipPowerChangesOnLastAdjustmentNewerThanSeconds);
    }

    [Theory]
    [InlineData(45, 15)]
    [InlineData(100, 15)]
    [InlineData(15, 5)]
    //Without a managed OCPP charging station there is no minimum.
    [InlineData(10, null)]
    public void AnIntervalMeetingTheMinimumIsValid(int skipPowerChanges, int? slowestInterval)
    {
        var result = new BaseConfigurationValidator().TestValidate(Configuration(skipPowerChanges, slowestInterval));

        result.ShouldNotHaveValidationErrorFor(x => x.SkipPowerChangesOnLastAdjustmentNewerThanSeconds);
    }

    [Fact]
    public void SwitchOnAndOffUseTheEffectiveInterval()
    {
        //Configured 25 s would allow one minute, but a station at 60 s raises the interval to 180 s, which needs 2 x 180 s.
        Assert.True(new BaseConfigurationValidator().TestValidate(Configuration(25, null, minutesUntilSwitch: 1))
            .Errors.All(e => e.PropertyName != nameof(DtoBaseConfiguration.MinutesUntilSwitchOn)));
        var result = new BaseConfigurationValidator().TestValidate(Configuration(25, 60, minutesUntilSwitch: 1));

        result.ShouldHaveValidationErrorFor(x => x.MinutesUntilSwitchOn).WithErrorMessage("Time until switch on needs to be at least twice as high as Skip Power changes interval (180 s).");
        result.ShouldHaveValidationErrorFor(x => x.MinutesUntilSwitchOff).WithErrorMessage("Time until switch off needs to be at least twice as high as Skip Power changes interval (180 s).");
        result = new BaseConfigurationValidator().TestValidate(Configuration(25, 60, minutesUntilSwitch: 4));
        result.ShouldNotHaveValidationErrorFor(x => x.MinutesUntilSwitchOn);
        result.ShouldNotHaveValidationErrorFor(x => x.MinutesUntilSwitchOff);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(60, true)]
    [InlineData(65, true)]
    [InlineData(300, true)]
    [InlineData(55, false)]
    [InlineData(305, false)]
    [InlineData(62, false)]
    public void TheMaximumMeterValueIntervalIsValidated(int? value, bool isValid)
    {
        var configuration = Configuration(25, null);
        configuration.OcppMaxMeterValueIntervalSeconds = value;

        var result = new BaseConfigurationValidator().TestValidate(configuration);

        Assert.Equal(isValid, result.Errors.All(e => e.PropertyName != nameof(DtoBaseConfiguration.OcppMaxMeterValueIntervalSeconds)));
    }

    [Fact]
    public void TheSlowestChargingStationIsNotStoredInTheConfigurationFile()
    {
        //ConfigurationWrapper.UpdateBaseConfigurationAsync stores the configuration through BaseConfigurationJson. The
        //slowest station is filled by the server on every load and must not end up in the file.
        var configuration = Configuration(25, 15);

        var storedJson = JsonConvert.SerializeObject(
            JsonConvert.DeserializeObject<BaseConfigurationJson>(JsonConvert.SerializeObject((BaseConfigurationBase)configuration)));

        Assert.DoesNotContain(nameof(DtoBaseConfiguration.SlowestChargingStation), storedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("EH000001", storedJson, StringComparison.Ordinal);
    }
}
