using TeslaSolarCharger.Server.Dtos;
using TeslaSolarCharger.Server.Dtos.Ocpp;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Helper;

namespace TeslaSolarCharger.Server.Services;

public class OcppChargePointConfigurationService(ILogger<OcppChargePointConfigurationService> logger,
    IOcppWebSocketConnectionHandlingService ocppWebSocketConnectionHandlingService,
    IConfigurationWrapper configurationWrapper) : IOcppChargePointConfigurationService
{
    private const string MeterValueSampleIntervalKey = "MeterValueSampleInterval";
    private const string ClockAlignedDataIntervalKey = "ClockAlignedDataInterval";
    private const string MeterValuesClockAlignedDataKey = "MeterValuesAlignedData";
    private const string MeterValuesSampledDataKey = "MeterValuesSampledData";
    private const string NumberOfConnectorsKey = "NumberOfConnectors";
    private const string ConnectorSwitch3To1PhaseSupportedKey = "ConnectorSwitch3to1PhaseSupported";

    private static readonly string[] MeterValuesData = ["Power.Active.Import", "Current.Import", "Voltage"];

    /// <summary>
    /// How long reading or changing a configuration key waits for the answer. Longer than for any other request: an
    /// innogy eBox professional S takes 5 to 9 seconds per GetConfiguration on a healthy connection and did not answer
    /// within 10 seconds after any boot, which got it refused and disconnected each time. Charging commands keep the short
    /// default, so waiting longer here delays none of them.
    /// </summary>
    internal static readonly TimeSpan ConfigurationRoundTripTimeout = TimeSpan.FromSeconds(30);

    public async Task<Result<object>> TriggerStatusNotification(string chargePointId, CancellationToken cancellationToken)
    {
        logger.LogTrace("{method}({chargePointId})", nameof(TriggerStatusNotification), chargePointId);
        return await TriggerMessage(chargePointId, RequestedMessage.StatusNotification, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<object>> TriggerMeterValues(string chargepointId, CancellationToken cancellationToken)
    {
        logger.LogTrace("{method}({chargePointId})", nameof(TriggerMeterValues), chargepointId);
        return await TriggerMessage(chargepointId, RequestedMessage.MeterValues, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result<object>> TriggerMessage(string chargepointId, RequestedMessage messageType,
        CancellationToken cancellationToken)
    {
        logger.LogTrace("{method}({chargePointId}, {messageType})", nameof(TriggerMessage), chargepointId, messageType);
        var request = new TriggerMessageRequest()
        {
            RequestedMessage = messageType,
        };

        try
        {
            var ocppResponse = await ocppWebSocketConnectionHandlingService.SendRequestAsync<TriggerMessageResponse>(chargepointId,
                "TriggerMessage",
                request,
                cancellationToken);
            if (ocppResponse.Status == TriggerMessageStatus.Accepted)
            {
                return new(ocppResponse, null, null);
            }
            return new(ocppResponse, $"The chargepoint responded with status {ocppResponse.Status}", null);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not send message to charge point {chargePointId} or charge point did not answer properly", chargepointId);
            return new(null, ex.Message, null);
        }
    }

    public async Task<Result<object>> RebootCharger(string chargepointId, CancellationToken cancellationToken)
    {
        logger.LogTrace("{method}({chargepointId})", nameof(RebootCharger), chargepointId);
        var request = new ResetRequest() { Type = ResetType.Hard, };

        try
        {
            var ocppResponse = await ocppWebSocketConnectionHandlingService.SendRequestAsync<ResetResponse>(chargepointId,
                "Reset",
                request,
                cancellationToken);
            if (ocppResponse.Status == ResetStatus.Accepted)
            {
                return new(ocppResponse, null, null);
            }
            return new(ocppResponse, $"The chargepoint responded with status {ocppResponse.Status}", null);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not send message to charge point {chargePointId} or charge point did not answer properly", chargepointId);
            return new(null, ex.Message, null);
        }
    }

    /// <summary>
    /// Whether the charge point can switch between one and three phases. ConnectorSwitch3to1PhaseSupported is an
    /// optional OCPP 1.6 key (Smart Charging profile) that some charge points (e.g. Easee) do not report at all; a missing
    /// or unreadable value therefore means "not supported" instead of a configuration error.
    /// </summary>
    /// <returns>An error only if the charge point did not answer.</returns>
    public async Task<Result<bool?>> CanSwitchBetween1And3Phases(string chargepointId, CancellationToken cancellationToken)
    {
        logger.LogTrace("{method}({chargepointId})", nameof(CanSwitchBetween1And3Phases), chargepointId);
        var configValue = await GetConfigurationValue(chargepointId, ConnectorSwitch3To1PhaseSupportedKey, cancellationToken);
        if (configValue.HasError)
        {
            return new(null, configValue.ErrorMessage, null);
        }

        if (bool.TryParse(configValue.Data, out var boolCanSwitchBetweenPhasesValue))
        {
            return new(boolCanSwitchBetweenPhasesValue, null, null);
        }

        if (string.IsNullOrWhiteSpace(configValue.Data))
        {
            //Valid OCPP: the key is optional, so a charge point without phase switching may simply not know it.
            logger.LogInformation("Charge point {chargePointId} does not report {key}, treating phase switching as not supported",
                chargepointId, ConnectorSwitch3To1PhaseSupportedKey);
        }
        else
        {
            //Not valid OCPP (the key is a boolean), so worth a look if the charge point actually can switch phases.
            logger.LogWarning("Charge point {chargePointId} reports an invalid {key} = {value}, treating phase switching as not supported",
                chargepointId, ConnectorSwitch3To1PhaseSupportedKey, configValue.Data);
        }
        return new(false, null, null);
    }

    public async Task<Result<int?>> NumberOfConnectors(string chargepointId, CancellationToken cancellationToken)
    {
        logger.LogTrace("{method}({chargepointId})", nameof(NumberOfConnectors), chargepointId);
        var configValue = await GetConfigurationValue(chargepointId, NumberOfConnectorsKey, cancellationToken);
        if (configValue.HasError)
        {
            return new(null, configValue.ErrorMessage, null);
        }

        if (configValue.Data == null)
        {
            logger.LogError("Could not get number of connectors for charge point {chargePointId}. Value was null", chargepointId);
            return new(null, "Value was null", null);
        }

        if (int.TryParse(configValue.Data, out var integerNumberOfConnectors))
        {
            return new(integerNumberOfConnectors, null, null);
        }

        return new(null, $"Could not parse number of connectors: {configValue.Data}", null);
    }

    /// <summary>
    /// Brings the meter value configuration of a charge point to what TSC needs. Every key is read on its own, as some
    /// charge points (e.g. Easee) only answer one key per GetConfiguration, and only keys with a different value are
    /// changed. All keys are attempted even after one was not accepted, so a single log shows every problem.
    /// <para>
    /// MeterValueSampleInterval is re-tested on every connect: TSC asks for five seconds and, if the charge point
    /// rejects that, raises it in five second steps up to the configured maximum.
    /// </para>
    /// </summary>
    /// <returns>The meter value sample interval in use and whether a reboot is needed, or an error naming every key the
    /// charge point did not accept (the charge point must then not be used).</returns>
    public async Task<Result<DtoChargePointMeterValueConfiguration>> ConfigureMeterValues(string chargepointId, CancellationToken cancellationToken)
    {
        logger.LogTrace("{method}({chargepointId})", nameof(ConfigureMeterValues), chargepointId);
        var notAcceptedKeys = new List<string>();
        var rebootRequired = false;

        var reportedInterval = await GetConfigurationValue(chargepointId, MeterValueSampleIntervalKey, cancellationToken).ConfigureAwait(false);
        if (reportedInterval.HasError)
        {
            return new(null, reportedInterval.ErrorMessage, null);
        }
        int? reportedIntervalSeconds = int.TryParse(reportedInterval.Data, out var parsedInterval) ? parsedInterval : null;
        var defaultInterval = OcppMeterValueIntervalHelper.DefaultMeterValueSampleIntervalSeconds;
        LogReportedValue(chargepointId, MeterValueSampleIntervalKey, reportedInterval.Data, defaultInterval.ToString(),
            reportedIntervalSeconds == defaultInterval);
        var intervalInUse = defaultInterval;
        if (reportedIntervalSeconds != defaultInterval)
        {
            var intervalChange = await SetMeterValuesSampleIntervalConfiguration(chargepointId, cancellationToken).ConfigureAwait(false);
            if (intervalChange.Data == null)
            {
                //Not answering at all: every further request would only wait for the timeout as well.
                return new(null, intervalChange.ErrorMessage, null);
            }
            if (intervalChange.HasError)
            {
                logger.LogWarning("Charge point {chargePointId} did not accept {key}: {errorMessage}", chargepointId, MeterValueSampleIntervalKey, intervalChange.ErrorMessage);
                notAcceptedKeys.Add(MeterValueSampleIntervalKey);
            }
            else
            {
                intervalInUse = intervalChange.Data.IntervalSeconds;
                logger.LogInformation("Charge point {chargePointId} accepted {key} = {value} ({status})", chargepointId, MeterValueSampleIntervalKey, intervalInUse, intervalChange.Data.Status);
                //As the interval is re-tested on every connect, a charge point that keeps its interval (e.g. rejects 5 s
                //and accepts 10 s again) would otherwise be rebooted on every connect.
                rebootRequired |= intervalChange.Data.Status == ConfigurationStatus.RebootRequired
                                  && intervalInUse != reportedIntervalSeconds;
            }
        }

        var maxIntervalSeconds = configurationWrapper.OcppMaxMeterValueIntervalSeconds();
        var meterValuesData = string.Join(",", MeterValuesData);
        var otherKeys = new (string Key, string ExpectedValue, Func<string?, bool> IsExpected)[]
        {
            (ClockAlignedDataIntervalKey, maxIntervalSeconds.ToString(), value => int.TryParse(value, out var interval) && interval == maxIntervalSeconds),
            (MeterValuesSampledDataKey, meterValuesData, IsMeterValuesSetToDefault),
            (MeterValuesClockAlignedDataKey, meterValuesData, IsMeterValuesSetToDefault),
        };
        foreach (var (key, expectedValue, isExpected) in otherKeys)
        {
            var reportedValue = await GetConfigurationValue(chargepointId, key, cancellationToken).ConfigureAwait(false);
            if (reportedValue.HasError)
            {
                return new(null, reportedValue.ErrorMessage, null);
            }
            var hasExpectedValue = isExpected(reportedValue.Data);
            LogReportedValue(chargepointId, key, reportedValue.Data, expectedValue, hasExpectedValue);
            if (hasExpectedValue)
            {
                continue;
            }

            var change = await SetOcppConfiguration(chargepointId, key, expectedValue, cancellationToken).ConfigureAwait(false);
            if (change.Data == null)
            {
                //Not answering at all: every further request would only wait for the timeout as well.
                return new(null, change.ErrorMessage, null);
            }
            if (change.HasError)
            {
                logger.LogWarning("Charge point {chargePointId} did not accept {key} = {value}: {errorMessage}", chargepointId, key, expectedValue, change.ErrorMessage);
                notAcceptedKeys.Add(key);
                continue;
            }
            logger.LogInformation("Charge point {chargePointId} accepted {key} = {value} ({status})", chargepointId, key, expectedValue, change.Data.Status);
            rebootRequired |= change.Data.Status == ConfigurationStatus.RebootRequired;
        }

        if (notAcceptedKeys.Count > 0)
        {
            return new(null, $"The charge point did not accept {string.Join(", ", notAcceptedKeys)}", null);
        }

        return new(new(intervalInUse, rebootRequired), null, null);
    }

    private void LogReportedValue(string chargepointId, string key, string? value, string expectedValue, bool hasExpectedValue)
    {
        logger.LogInformation("Charge point {chargePointId} reports {key} = {value} (expected {expected}): {result}",
            chargepointId, key, value, expectedValue, hasExpectedValue ? "ok" : "needs to be changed");
    }

    public async Task<Result<GetConfigurationResponse>> GetOcppConfigurations(string chargepointId, string configurationKey, CancellationToken cancellationToken)
    {
        logger.LogTrace("{method}({chargepointId}, {configurationKey})", nameof(GetOcppConfigurations), chargepointId, configurationKey);
        var getConfigurationRequest = new GetConfigurationRequest()
        {
            Key = new List<string> { configurationKey },
        };
        try
        {
            var ocppResponse = await ocppWebSocketConnectionHandlingService.SendRequestAsync<GetConfigurationResponse>(chargepointId,
                "GetConfiguration",
                getConfigurationRequest,
                cancellationToken,
                ConfigurationRoundTripTimeout);
            return new(ocppResponse, null, null);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not send message to charge point {chargePointId} or charge point did not answer properly", chargepointId);
            return new(null, ex.Message, null);
        }
    }

    public async Task<Result<ChangeConfigurationResponse>> SetMeterValuesSampledDataConfiguration(string chargePointId,
        CancellationToken cancellationToken)
    {
        logger.LogTrace("{method}({charegPointId})", nameof(SetMeterValuesSampledDataConfiguration), chargePointId);
        var response = await SetOcppConfiguration(chargePointId, MeterValuesSampledDataKey, string.Join(",", MeterValuesData), cancellationToken);
        return response;
    }

    /// <summary>
    /// Sets MeterValueSampleInterval to the default and, each time the charge point answers Rejected, retries with an
    /// interval five seconds longer, up to the configured maximum meter value interval. Some charge points (e.g.
    /// Easee) reject five seconds. Any other answer than Rejected ends the attempts, as a longer interval will not
    /// change it.
    /// </summary>
    /// <returns>The interval the charge point accepted together with its answer. If none was accepted an error, with the
    /// last answer as data, or without data if the charge point did not answer at all.</returns>
    public async Task<Result<DtoMeterValueSampleIntervalChange>> SetMeterValuesSampleIntervalConfiguration(string chargePointId,
        CancellationToken cancellationToken)
    {
        logger.LogTrace("{method}({charegPointId})", nameof(SetMeterValuesSampleIntervalConfiguration), chargePointId);
        var maxInterval = configurationWrapper.OcppMaxMeterValueIntervalSeconds();
        var lastTriedInterval = OcppMeterValueIntervalHelper.DefaultMeterValueSampleIntervalSeconds;
        for (var interval = OcppMeterValueIntervalHelper.DefaultMeterValueSampleIntervalSeconds;
             interval <= maxInterval;
             interval += OcppMeterValueIntervalHelper.MeterValueSampleIntervalStepSeconds)
        {
            lastTriedInterval = interval;
            var response = await SetOcppConfiguration(chargePointId, MeterValueSampleIntervalKey, interval.ToString(), cancellationToken);
            if (!response.HasError)
            {
                //Can not be null if HasError is false
                return new(new(interval, response.Data!.Status), null, null);
            }

            //Data is null if the charge point could not be reached or did not answer properly.
            if (response.Data == null)
            {
                return new(null, response.ErrorMessage, null);
            }

            if (response.Data.Status != ConfigurationStatus.Rejected)
            {
                return new(new(interval, response.Data.Status), $"The charge point answered {response.Data.Status} to a meter value sample interval of {interval} seconds", null);
            }
        }

        return new(new(lastTriedInterval, ConfigurationStatus.Rejected),
            $"The charge point rejected every meter value sample interval from {OcppMeterValueIntervalHelper.DefaultMeterValueSampleIntervalSeconds} to {lastTriedInterval} seconds", null);
    }

    private async Task<Result<string?>> GetConfigurationValue(string chargepointId, string configurationKey, CancellationToken cancellationToken)
    {
        var configurationResponse = await GetOcppConfigurations(chargepointId, configurationKey, cancellationToken);
        if (configurationResponse.HasError)
        {
            logger.LogError("Could not get configuration key {configurationKey} for charge point {chargePointId}. Error message: {errorMessage}", configurationKey, chargepointId, configurationResponse.ErrorMessage);
            return new(null, configurationResponse.ErrorMessage, null);
        }

        var value = configurationResponse.Data?.ConfigurationKey?.FirstOrDefault()?.Value;
        return new(value, null, null);
    }

    private bool IsMeterValuesSetToDefault(string? value)
    {
        if (value == null)
        {
            return true;
        }
        //OCPP 1.6 lists are comma separated, but some charge points (e.g. Compleo/innogy eBox professional) report and
        //store them with a space after each comma. Not ignoring it made the value never match, so it was set again on every
        //connect, and its RebootRequired answer rebooted the charge point on every connect.
        var meterValuesSet = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        return meterValuesSet.SetEquals(MeterValuesData);
    }

    private async Task<Result<ChangeConfigurationResponse>> SetOcppConfiguration(string chargepointId, string key, string value, CancellationToken cancellationToken)
    {
        logger.LogTrace("{method}({chargepointId}, {key}, {value})", nameof(SetOcppConfiguration), chargepointId, key, value);
        var changeConfigurationRequest = new ChangeConfigurationRequest()
        {
            Key = key,
            Value = value,
        };
        try
        {
            var ocppResponse = await ocppWebSocketConnectionHandlingService.SendRequestAsync<ChangeConfigurationResponse>(chargepointId,
                "ChangeConfiguration",
                changeConfigurationRequest,
                cancellationToken,
                ConfigurationRoundTripTimeout);
            logger.LogDebug("Charge point {chargePointId} answered {status} to setting {key} = {value}", chargepointId, ocppResponse.Status, key, value);
            if (ocppResponse.Status == ConfigurationStatus.Accepted || ocppResponse.Status == ConfigurationStatus.RebootRequired)
            {
                return new Result<ChangeConfigurationResponse>(ocppResponse, null, null);
            }

            return new Result<ChangeConfigurationResponse>(ocppResponse,
                $"The chargepoint responded with configuration status {ocppResponse.Status}", null);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not send message to charge point {chargePointId} or charge point did not answer properly", chargepointId);
            return new(null, ex.Message, null);
        }
    }
}

/* Options to set for key "MeterValuesSampledData":
   Current.Export Instantaneous current flow from EV
   Current.Import Instantaneous current flow to EV
   Current.Offered Maximum current offered to EV
   Energy.Active.Export.Register Numerical value read from the "active electrical energy" (Wh or kWh) register of the (most authoritative)
   electrical meter measuring energy exported (to the grid).
   Energy.Active.Import.Register Numerical value read from the "active electrical energy" (Wh or kWh) register of the (most authoritative)
   electrical meter measuring energy imported (from the grid supply).
   Energy.Reactive.Export.Register Numerical value read from the "reactive electrical energy" (VARh or kVARh) register of the (most
   authoritative) electrical meter measuring energy exported (to the grid).
   Energy.Reactive.Import.Register Numerical value read from the "reactive electrical energy" (VARh or kVARh) register of the (most
   authoritative) electrical meter measuring energy imported (from the grid supply).
   Energy.Active.Export.Interval Absolute amount of "active electrical energy" (Wh or kWh) exported (to the grid) during an associated time
   "interval", specified by a Metervalues ReadingContext, and applicable interval duration configuration values
   (in seconds) for "ClockAlignedDataInterval" and "MeterValueSampleInterval".
   Energy.Active.Import.Interval Absolute amount of "active electrical energy" (Wh or kWh) imported (from the grid supply) during an
   associated time "interval", specified by a Metervalues ReadingContext, and applicable interval duration
   configuration values (in seconds) for "ClockAlignedDataInterval" and "MeterValueSampleInterval".
   Energy.Reactive.Export.Interval Absolute amount of "reactive electrical energy" (VARh or kVARh) exported (to the grid) during an associated
   time "interval", specified by a Metervalues ReadingContext, and applicable interval duration configuration
   values (in seconds) for "ClockAlignedDataInterval" and "MeterValueSampleInterval".
   Energy.Reactive.Import.Interval Absolute amount of "reactive electrical energy" (VARh or kVARh) imported (from the grid supply) during an
   associated time "interval", specified by a Metervalues ReadingContext, and applicable interval duration
   configuration values (in seconds) for "ClockAlignedDataInterval" and "MeterValueSampleInterval".
   Frequency Instantaneous reading of powerline frequency. NOTE: OCPP 1.6 does not have a UnitOfMeasure for
   frequency, the UnitOfMeasure for any SampledValue with measurand: Frequency is Hertz.
   Power.Active.Export Instantaneous active power exported by EV. (W or kW)
   Power.Active.Import Instantaneous active power imported by EV. (W or kW)
   Power.Factor Instantaneous power factor of total energy flow
   Power.Offered Maximum power offered to EV
   Power.Reactive.Export Instantaneous reactive power exported by EV. (var or kvar)
   Power.Reactive.Import Instantaneous reactive power imported by EV. (var or kvar)
   RPM Fan speed in RPM
   SoC State of charge of charging vehicle in percentage
   Temperature Temperature reading inside Charge Point.
   Voltage Instantaneous AC RMS supply voltage
 */

