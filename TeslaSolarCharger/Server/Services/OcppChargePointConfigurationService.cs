using TeslaSolarCharger.Server.Dtos;
using TeslaSolarCharger.Server.Dtos.Ocpp;
using TeslaSolarCharger.Server.Services.Contracts;

namespace TeslaSolarCharger.Server.Services;

public class OcppChargePointConfigurationService(ILogger<OcppChargePointConfigurationService> logger,
    IOcppWebSocketConnectionHandlingService ocppWebSocketConnectionHandlingService) : IOcppChargePointConfigurationService
{
    private const string MeterValueSampleIntervalKey = "MeterValueSampleInterval";
    private const string ClockAlignedDataIntervalKey = "ClockAlignedDataInterval";
    private const string MeterValuesClockAlignedDataKey = "MeterValuesAlignedData";
    private const string MeterValuesSampledDataKey = "MeterValuesSampledData";
    private const string NumberOfConnectorsKey = "NumberOfConnectors";
    private const string ConnectorSwitch3To1PhaseSupportedKey = "ConnectorSwitch3to1PhaseSupported";

    /// <summary>The MeterValueSampleInterval TSC asks for first; every charge point that accepts it keeps working as before.</summary>
    public const int MeterValueSampleIntervalDefaultSeconds = 5;
    /// <summary>Step by which the interval is raised each time a charge point rejects it.</summary>
    internal const int MeterValueSampleIntervalStepSeconds = 5;
    /// <summary>
    /// Longest interval that is still offered. TSC sets ClockAlignedDataInterval to 60 seconds, so sampled values
    /// arriving less often than that add nothing, and 3.5 x 60 s between power changes is already a slow control loop.
    /// </summary>
    internal const int MeterValueSampleIntervalMaxSeconds = 60;
    private const int ClockAlignedDataIntervalDefaultValue = 60;
    private readonly HashSet<string> _meterValuesDataDefaultValue = ["Power.Active.Import","Current.Import","Voltage"];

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

    public async Task<Result<bool?>> CanSwitchBetween1And3Phases(string chargepointId, CancellationToken cancellationToken)
    {
        logger.LogTrace("{method}({chargepointId})", nameof(CanSwitchBetween1And3Phases), chargepointId);
        var configValue = await GetConfigurationValue(chargepointId, ConnectorSwitch3To1PhaseSupportedKey, cancellationToken);
        if (configValue.HasError)
        {
            return new(null, configValue.ErrorMessage, null);
        }

        if (configValue.Data == null)
        {
            logger.LogError("Could not get can switch between phases for charge point {chargePointId}. Value was null", chargepointId);
            return new(null, "Value was null", null);
        }

        if (bool.TryParse(configValue.Data, out var boolCanSwitchBetweenPhasesValue))
        {
            return new(boolCanSwitchBetweenPhasesValue, null, null);
        }

        return new(null, $"Could not parse boolean of can switch phases: {configValue.Data}", null);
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

    public async Task<Result<bool?>> IsReconfigurationRequired(string chargepointId, int expectedMeterValueSampleIntervalSeconds,
        CancellationToken cancellationToken)
    {
        logger.LogTrace("{method}({chargepointId}, {expectedMeterValueSampleIntervalSeconds})", nameof(IsReconfigurationRequired), chargepointId, expectedMeterValueSampleIntervalSeconds);

        //Every key is read and logged, also after the first mismatch, so a single log shows what the charge point
        //reports for each of them. Every key is requested on its own as some charge points (e.g. Easee) only answer one
        //key per GetConfiguration.
        var expectedMeterValuesData = string.Join(",", _meterValuesDataDefaultValue);
        var checks = new (string Key, string Expected, Func<string?, bool> IsExpected)[]
        {
            (MeterValueSampleIntervalKey, expectedMeterValueSampleIntervalSeconds.ToString(),
                value => int.TryParse(value, out var interval) && interval == expectedMeterValueSampleIntervalSeconds),
            (ClockAlignedDataIntervalKey, ClockAlignedDataIntervalDefaultValue.ToString(),
                value => value == ClockAlignedDataIntervalDefaultValue.ToString()),
            (MeterValuesSampledDataKey, expectedMeterValuesData, IsMeterValuesSetToDefault),
            (MeterValuesClockAlignedDataKey, expectedMeterValuesData, IsMeterValuesSetToDefault),
        };
        var reconfigurationRequired = false;
        foreach (var check in checks)
        {
            var configurationValue = await GetConfigurationValue(chargepointId, check.Key, cancellationToken);
            if (configurationValue.HasError)
            {
                return new(null, configurationValue.ErrorMessage, null);
            }

            var isExpected = check.IsExpected(configurationValue.Data);
            logger.LogInformation("Charge point {chargePointId} reports {key} = {value} (expected {expected}): {result}",
                chargepointId, check.Key, configurationValue.Data, check.Expected, isExpected ? "ok" : "needs to be changed");
            reconfigurationRequired |= !isExpected;
        }

        return new(reconfigurationRequired, null, null);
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
                cancellationToken);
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
        var response = await SetOcppConfiguration(chargePointId, MeterValuesSampledDataKey, "Power.Active.Import,Current.Import,Voltage", cancellationToken);
        return response;
    }

    /// <summary>
    /// Sets MeterValueSampleInterval to the default and, each time the charge point answers Rejected, retries with an
    /// interval five seconds longer, up to <see cref="MeterValueSampleIntervalMaxSeconds"/>. Some charge points (e.g.
    /// Easee) reject five seconds. Any other answer than Rejected ends the attempts, as a longer interval will not
    /// change it.
    /// </summary>
    /// <returns>The interval the charge point accepted together with its answer, or an error if none was accepted.</returns>
    public async Task<Result<DtoMeterValueSampleIntervalChange>> SetMeterValuesSampleIntervalConfiguration(string chargePointId,
        CancellationToken cancellationToken)
    {
        logger.LogTrace("{method}({charegPointId})", nameof(SetMeterValuesSampleIntervalConfiguration), chargePointId);
        for (var interval = MeterValueSampleIntervalDefaultSeconds;
             interval <= MeterValueSampleIntervalMaxSeconds;
             interval += MeterValueSampleIntervalStepSeconds)
        {
            var response = await SetOcppConfiguration(chargePointId, MeterValueSampleIntervalKey, interval.ToString(), cancellationToken);
            if (!response.HasError)
            {
                //Can not be null if HasError is false
                return new(new(interval, response.Data!.Status), null, null);
            }

            //Data is null if the charge point could not be reached or did not answer properly.
            if (response.Data?.Status != ConfigurationStatus.Rejected)
            {
                return new(null, response.ErrorMessage, null);
            }
        }

        return new(null, $"The charge point rejected every meter value sample interval from {MeterValueSampleIntervalDefaultSeconds} to {MeterValueSampleIntervalMaxSeconds} seconds", null);
    }

    public async Task<Result<ChangeConfigurationResponse>> SetMeterValuesClockAligedDataConfiguration(string chargePointId,
        CancellationToken cancellationToken)
    {
        logger.LogTrace("{method}({charegPointId})", nameof(SetMeterValuesClockAligedDataConfiguration), chargePointId);
        var response = await SetOcppConfiguration(chargePointId, MeterValuesClockAlignedDataKey, "Power.Active.Import,Current.Import,Voltage", cancellationToken);
        return response;
    }

    public async Task<Result<ChangeConfigurationResponse>> SetMeterValuesClockAlignedIntervalConfiguration(string chargePointId,
        CancellationToken cancellationToken)
    {
        logger.LogTrace("{method}({charegPointId})", nameof(SetMeterValuesClockAlignedIntervalConfiguration), chargePointId);
        var response = await SetOcppConfiguration(chargePointId, ClockAlignedDataIntervalKey, ClockAlignedDataIntervalDefaultValue.ToString(), cancellationToken);
        return response;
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
        var meterValuesSet = value.Split(',').ToHashSet();
        return meterValuesSet.SetEquals(_meterValuesDataDefaultValue);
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
                cancellationToken);
            logger.LogInformation("Charge point {chargePointId} answered {status} to setting {key} = {value}", chargepointId, ocppResponse.Status, key, value);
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

