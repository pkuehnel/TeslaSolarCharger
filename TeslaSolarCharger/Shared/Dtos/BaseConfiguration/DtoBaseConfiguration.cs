using FluentValidation;
using TeslaSolarCharger.Shared.Dtos.ChargingStation;
using TeslaSolarCharger.Shared.Helper;
using TeslaSolarCharger.Shared.Resources;

namespace TeslaSolarCharger.Shared.Dtos.BaseConfiguration;

public class DtoBaseConfiguration : BaseConfigurationBase
{
    /// <summary>
    /// Filled by the server when the configuration is loaded, so the validation can tell which charging station needs a
    /// longer time between power changes. Not stored: the configuration file only holds <see cref="BaseConfigurationBase"/>.
    /// </summary>
    public DtoSlowestChargingStation? SlowestChargingStation { get; set; }
}


public class BaseConfigurationValidator : AbstractValidator<DtoBaseConfiguration>
{
    private static int? MinimumSkipPowerChangesSeconds(DtoBaseConfiguration model)
        => OcppMeterValueIntervalHelper.MinimumSkipPowerChangesSeconds(model.SlowestChargingStation?.MeterValueSampleIntervalSeconds);

    private static int EffectiveSkipPowerChangesSeconds(DtoBaseConfiguration model)
        => OcppMeterValueIntervalHelper.EffectiveSkipPowerChangesSeconds(model.SkipPowerChangesOnLastAdjustmentNewerThanSeconds,
            model.SlowestChargingStation?.MeterValueSampleIntervalSeconds);

    public BaseConfigurationValidator()
    {
        When(x => x.UseTeslaMateAsDataSource, () =>
        {
            RuleFor(x => x.UseTeslaMateIntegration)
                .Equal(true);
        });

        When(x => x.UseTeslaMateIntegration, () =>
        {
            RuleFor(x => x.TeslaMateDbServer)
                .NotEmpty();
            RuleFor(x => x.TeslaMateDbPort)
                .NotEmpty();
            RuleFor(x => x.TeslaMateDbDatabaseName)
                .NotEmpty();
            RuleFor(x => x.TeslaMateDbUser)
                .NotEmpty();
            RuleFor(x => x.TeslaMateDbPassword)
                .NotEmpty();
            RuleFor(x => x.MosquitoServer)
                .NotEmpty();
        });

        RuleFor(x => x.MqttClientIdPrefix)
            .MaximumLength(StaticConstants.MaxMqttPrefixLength);

        RuleFor(x => x.HomeGeofenceRadius)
            .GreaterThan(0);

        When(x => x.UsePredictedSolarPowerGenerationForChargingSchedules, () =>
        {
            RuleFor(x => x.PredictSolarPowerGeneration)
                .Equal(true)
                .WithMessage("When Use Predicted Solar Power Generation For Charging Schedules is enabled you also need to enable Predict Solar Power Generation.");
        });

        When(x => x.DynamicHomeBatteryMinSoc == true, () =>
        {
            RuleFor(x => x.PredictSolarPowerGeneration)
                .Equal(true)
                .WithMessage("When Dynamic Home Battery Min Soc is set, Solar Power Prediction is required.");
            RuleFor(x => x.HomeBatteryUsableEnergy)
                .NotEmpty();
            RuleFor(x => x.HomeBatteryChargingPower)
                .NotEmpty();
        });
        RuleFor(x => x.UpdateIntervalSeconds)
            .NotEmpty()
            .Must((model, value) => value >= (model.PvValueUpdateIntervalSeconds * 2))
            .WithMessage("Update interval needs to be at least twice as high as PV Value Refresh Interval.");

        RuleFor(x => x.MaxModbusErrorBackoffDuration)
            .NotEmpty()
            .Must((model, value) => value >= (model.PvValueUpdateIntervalSeconds * 2))
            .WithMessage("Modbus error backoff time needs to be at least twice as high as PV Value Refresh Interval.");

        RuleFor(x => x.UpdateIntervalSeconds)
            .GreaterThanOrEqualTo(1);

        RuleFor(x => x.PvValueUpdateIntervalSeconds)
            .NotEmpty()
            .GreaterThanOrEqualTo(1);

        RuleFor(x => x.SkipPowerChangesOnLastAdjustmentNewerThanSeconds)
            .GreaterThanOrEqualTo(0);

        RuleFor(x => x.SkipPowerChangesOnLastAdjustmentNewerThanSeconds)
            .Must((model, value) => value >= (MinimumSkipPowerChangesSeconds(model) ?? 0))
            .WithMessage(model => $"Charging station {model.SlowestChargingStation?.ChargepointId} sends meter values every {model.SlowestChargingStation?.MeterValueSampleIntervalSeconds} s, therefore the whole control interval must be at least {OcppMeterValueIntervalHelper.SkipPowerChangesFactor} x {model.SlowestChargingStation?.MeterValueSampleIntervalSeconds} s = {MinimumSkipPowerChangesSeconds(model)} s. If that charging station is no longer used, delete it; a longer interval is re-checked whenever it reconnects.");

        RuleFor(x => x.OcppMaxMeterValueIntervalSeconds)
            .InclusiveBetween(OcppMeterValueIntervalHelper.MinMaxMeterValueIntervalSeconds, OcppMeterValueIntervalHelper.MaxMaxMeterValueIntervalSeconds)
            .Must(value => value % OcppMeterValueIntervalHelper.MeterValueSampleIntervalStepSeconds == 0)
            .WithMessage($"Needs to be a multiple of {OcppMeterValueIntervalHelper.MeterValueSampleIntervalStepSeconds} seconds, as the meter value sample interval is raised in steps of {OcppMeterValueIntervalHelper.MeterValueSampleIntervalStepSeconds} seconds.")
            .When(x => x.OcppMaxMeterValueIntervalSeconds != null);

        //Uses the interval that is actually applied, which a slow charging station can raise above the configured one.
        var minimumSwitchOnAndOffToSkipInterval = 60 * 2;
        RuleFor(x => x.MinutesUntilSwitchOn)
            .NotEmpty()
            .Must((model, value) => (value * minimumSwitchOnAndOffToSkipInterval) >= EffectiveSkipPowerChangesSeconds(model))
            .WithMessage(model => $"Time until switch on needs to be at least twice as high as Skip Power changes interval ({EffectiveSkipPowerChangesSeconds(model)} s).");

        RuleFor(x => x.MinutesUntilSwitchOff)
            .NotEmpty()
            .Must((model, value) => (value * minimumSwitchOnAndOffToSkipInterval) >= EffectiveSkipPowerChangesSeconds(model))
            .WithMessage(model => $"Time until switch off needs to be at least twice as high as Skip Power changes interval ({EffectiveSkipPowerChangesSeconds(model)} s).");

        RuleFor(x => x.HttpsAdditionalHostNames)
            .Must(value => GetInvalidHttpsHostNames(value).Count == 0)
            .WithMessage(x => $"Not a host name or IP address: {string.Join(", ", GetInvalidHttpsHostNames(x.HttpsAdditionalHostNames))}");

        RuleFor(x => x.HttpsAdditionalHostNames)
            .Must(value => HttpsHostNameHelper.SplitHostNames(value).Count <= HttpsHostNameHelper.MaxConfiguredHostNames)
            .WithMessage($"Enter at most {HttpsHostNameHelper.MaxConfiguredHostNames} host names or IP addresses.");
    }

    private static List<string> GetInvalidHttpsHostNames(string? hostNames) =>
        HttpsHostNameHelper.SplitHostNames(hostNames).Where(hostName => !HttpsHostNameHelper.IsValidHostName(hostName)).ToList();
}
