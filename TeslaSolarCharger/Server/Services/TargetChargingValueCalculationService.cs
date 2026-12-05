using Microsoft.EntityFrameworkCore;
using TeslaSolarCharger.Model.Contracts;
using TeslaSolarCharger.Server.Dtos.ChargingServiceV2;
using TeslaSolarCharger.Server.Helper;
using TeslaSolarCharger.Server.Helper.Contracts;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos;
using TeslaSolarCharger.Shared.Dtos.Contracts;
using TeslaSolarCharger.Shared.Dtos.Home;
using TeslaSolarCharger.Shared.Dtos.Settings;
using TeslaSolarCharger.Shared.Enums;
using TeslaSolarCharger.Shared.Localization;
using TeslaSolarCharger.Shared.Resources.Contracts;

namespace TeslaSolarCharger.Server.Services;

public class TargetChargingValueCalculationService : ITargetChargingValueCalculationService
{
    private readonly ILogger<TargetChargingValueCalculationService> _logger;
    private readonly ITeslaSolarChargerContext _context;
    private readonly ISettings _settings;
    private readonly IConfigurationWrapper _configurationWrapper;
    private readonly IConstants _constants;
    private readonly ICarChargeRestartHysteresis _carChargeRestartHysteresis;
    private readonly INotChargingWithExpectedPowerReasonHelper _notChargingWithExpectedPowerReasonHelper;
    private readonly IShouldStartStopChargingCalculator _shouldStartStopChargingCalculator;

    public TargetChargingValueCalculationService(ILogger<TargetChargingValueCalculationService> logger,
        ITeslaSolarChargerContext context,
        ISettings settings,
        IConfigurationWrapper configurationWrapper,
        IConstants constants,
        INotChargingWithExpectedPowerReasonHelper notChargingWithExpectedPowerReasonHelper,
        IShouldStartStopChargingCalculator shouldStartStopChargingCalculator,
        ICarChargeRestartHysteresis carChargeRestartHysteresis)
    {
        _carChargeRestartHysteresis = carChargeRestartHysteresis;
        _logger = logger;
        _context = context;
        _settings = settings;
        _configurationWrapper = configurationWrapper;
        _constants = constants;
        _notChargingWithExpectedPowerReasonHelper = notChargingWithExpectedPowerReasonHelper;
        _shouldStartStopChargingCalculator = shouldStartStopChargingCalculator;
    }

    public async Task AppendTargetValues(List<DtoTargetChargingValues> targetChargingValues,
        List<DtoChargingSchedule> activeChargingSchedules, DateTimeOffset currentDate, int powerToControl, int reduceMaxCombinedCurrentBy,
        CancellationToken cancellationToken)
    {
        _logger.LogTrace("{method}({@targetChargingValues}, {@activeChargingSchedules}, {currentDate}, {powerToControl})",
            nameof(AppendTargetValues), targetChargingValues, activeChargingSchedules, currentDate, powerToControl);
        var maxCombinedCurrent = (decimal)(_configurationWrapper.MaxCombinedCurrent() - reduceMaxCombinedCurrentBy);
        var additionalHomeBatteryDischargePower = 0;
        var dischargeHomeBatteryToMinSocDuringDay = _configurationWrapper.DischargeHomeBatteryToMinSocDuringDay();
        _logger.LogTrace("{variableName}: {value}", nameof(dischargeHomeBatteryToMinSocDuringDay), dischargeHomeBatteryToMinSocDuringDay);
        var nextSunEvent = _settings.NextSunEvent;
        _logger.LogTrace("{variableName}: {value}", nameof(nextSunEvent), nextSunEvent);
        var homeBatterySoc = _settings.HomeBatterySoc;
        _logger.LogTrace("{variableName}: {value}", nameof(homeBatterySoc), homeBatterySoc);
        var homeBatteryMinSoc = _configurationWrapper.HomeBatteryMinSoc();
        _logger.LogTrace("{variableName}: {value}", nameof(homeBatteryMinSoc), homeBatteryMinSoc);
        _logger.LogTrace("{variableName}: {value}", nameof(_settings.IsHomeBatteryDischargingActive), _settings.IsHomeBatteryDischargingActive);
        const int homebatteryDischargeThreshold = 10;
        if (dischargeHomeBatteryToMinSocDuringDay
            && nextSunEvent == NextSunEvent.Sunset
            && ((homeBatterySoc > homeBatteryMinSoc && _settings.IsHomeBatteryDischargingActive)
                || (homeBatterySoc > (homeBatteryMinSoc + homebatteryDischargeThreshold))))
        {
            _settings.IsHomeBatteryDischargingActive = true;
            additionalHomeBatteryDischargePower = _configurationWrapper.HomeBatteryDischargingPower() ?? 0;
            var maxInverterAcPower = _configurationWrapper.MaxInverterAcPower();
            _logger.LogTrace("Max inverter AC Power: {maxInverterAcPower}", maxInverterAcPower);
            if (maxInverterAcPower != null)
            {
                //calculate ac overload if fully adding additionalHomeBatteryDischargePower
                var inverterAcOverload = (maxInverterAcPower.Value - _settings.InverterPower - additionalHomeBatteryDischargePower) * -1;
                _logger.LogTrace("inverter AC overload: {overload}W", inverterAcOverload);
                if (inverterAcOverload > 0)
                {
                    _logger.LogTrace("As inverter power is higher than max inverter AC power, additional home battery discharge power is reduced by overload {overload}W", inverterAcOverload);
                    additionalHomeBatteryDischargePower -= inverterAcOverload.Value;
                    if (additionalHomeBatteryDischargePower < 0)
                    {
                        additionalHomeBatteryDischargePower = 0;
                    }
                }
            }
            _logger.LogTrace("Added additional home battery discharge power of {additionalHomeBatteryDischargePower}W", additionalHomeBatteryDischargePower);
        }
        else
        {
            _settings.IsHomeBatteryDischargingActive = false;
        }

        var carElements = await _shouldStartStopChargingCalculator.GetCarElements().ConfigureAwait(false);
        var ocppElements = await _shouldStartStopChargingCalculator.GetOcppElements().ConfigureAwait(false);


        foreach (var loadPoint in targetChargingValues
                     .Where(t => activeChargingSchedules.Any(c => c.CarId == t.LoadPoint.CarId && c.OcppChargingConnectorId == t.LoadPoint.ChargingConnectorId && (c.TargetMinPower > 0 || c.TargetHomeBatteryPower > 0)))
                     .OrderBy(x => x.LoadPoint.ChargingPriority))
        {
            var chargingSchedule = activeChargingSchedules.First(c => c.CarId == loadPoint.LoadPoint.CarId && c.OcppChargingConnectorId == loadPoint.LoadPoint.ChargingConnectorId && (c.TargetMinPower > 0 || c.TargetHomeBatteryPower > 0));
            var constraintValues = await GetConstraintValues(loadPoint.LoadPoint.CarId,
                loadPoint.LoadPoint.ChargingConnectorId, loadPoint.LoadPoint.ManageChargingPowerByCar, currentDate, maxCombinedCurrent,
                cancellationToken).ConfigureAwait(false);
            if (constraintValues.IsCarFullyCharged == true)
            {
                _notChargingWithExpectedPowerReasonHelper.AddLoadPointSpecificReason(loadPoint.LoadPoint.CarId, loadPoint.LoadPoint.ChargingConnectorId,
                    new(TranslationKeys.NotChargingReasonCarNotAllowing));
            }
            //TargetHomeBatteryPower is a discharge power budget, not a fixed charging power: powerToControl already
            //includes the current home battery power, so adding the budget on top makes the loadpoint consume exactly
            //the budget from the home battery while other consumers like the house are covered without using grid power.
            var homeBatteryDischargeBudget = 0;
            //With dynamic home battery min soc enabled HomeBatteryMinSoc is autoupdated to the current dynamic value by the HomeBatteryMinSocRefreshJob
            if ((chargingSchedule.TargetHomeBatteryPower > 0)
                && (_settings.HomeBatterySoc > _configurationWrapper.HomeBatteryMinSoc()))
            {
                homeBatteryDischargeBudget = chargingSchedule.TargetHomeBatteryPower.Value;
            }

            //The schedule budget and the day discharge power are delivered by the same home battery, so only the larger one is granted
            var grantedHomeBatteryDischargePower = Math.Max(additionalHomeBatteryDischargePower, homeBatteryDischargeBudget);
            var targetPower = Math.Max(chargingSchedule.TargetMinPower, powerToControl + grantedHomeBatteryDischargePower);

            _shouldStartStopChargingCalculator.SetStartStopChargingForLoadPoint(loadPoint.LoadPoint, targetPower, carElements, ocppElements, currentDate);

            loadPoint.TargetValues = GetTargetValue(constraintValues, loadPoint.LoadPoint, targetPower, true, currentDate);
            var estimatedCurrentUsage = CalculateEstimatedCurrentUsage(loadPoint, constraintValues);
            maxCombinedCurrent -= estimatedCurrentUsage;
            var estimatedPowerUsage = CalculateEstimatedPowerUsage(loadPoint, estimatedCurrentUsage, constraintValues.MaxPhases);
            (powerToControl, additionalHomeBatteryDischargePower) = RecalculatePowerToControlValues(powerToControl, additionalHomeBatteryDischargePower, estimatedPowerUsage);
        }

        var ascending = (powerToControl + additionalHomeBatteryDischargePower) > 0;
        foreach (var loadPoint in (ascending
                     ? targetChargingValues.Where(t => t.TargetValues == default).OrderBy(x => x.LoadPoint.ChargingPriority)
                     : targetChargingValues.Where(t => t.TargetValues == default).OrderByDescending(x => x.LoadPoint.ChargingPriority)))
        {
            var constraintValues = await GetConstraintValues(loadPoint.LoadPoint.CarId,
                loadPoint.LoadPoint.ChargingConnectorId, loadPoint.LoadPoint.ManageChargingPowerByCar, currentDate, maxCombinedCurrent,
                cancellationToken).ConfigureAwait(false);
            if (constraintValues.IsCarFullyCharged == true)
            {
                _notChargingWithExpectedPowerReasonHelper.AddLoadPointSpecificReason(loadPoint.LoadPoint.CarId, loadPoint.LoadPoint.ChargingConnectorId,
                    new(TranslationKeys.NotChargingReasonCarNotAllowing));
            }

            var powerToControlIncludingHomeBatteryDischargePower = powerToControl;
            if (loadPoint.LoadPoint.IsDrawingPower() || (_configurationWrapper.HomeBatteryMinSoc() < (_settings.HomeBatterySoc + homebatteryDischargeThreshold)))
            {
                _logger.LogTrace("Adding additional home battery discharge power ({additionalHomeBatteryDischargePower}W) to loadpoint ({carId}, {connectorId})", additionalHomeBatteryDischargePower, loadPoint.LoadPoint.CarId, loadPoint.LoadPoint.ChargingConnectorId);
                powerToControlIncludingHomeBatteryDischargePower += additionalHomeBatteryDischargePower;
            }
            _shouldStartStopChargingCalculator.SetStartStopChargingForLoadPoint(loadPoint.LoadPoint, powerToControlIncludingHomeBatteryDischargePower, carElements, ocppElements, currentDate);
            loadPoint.TargetValues = GetTargetValue(constraintValues, loadPoint.LoadPoint, powerToControlIncludingHomeBatteryDischargePower, false, currentDate);
            var estimatedCurrentUsage = CalculateEstimatedCurrentUsage(loadPoint, constraintValues);
            maxCombinedCurrent -= estimatedCurrentUsage;
            var estimatedPowerUsage = CalculateEstimatedPowerUsage(loadPoint, estimatedCurrentUsage, constraintValues.MaxPhases);
            (powerToControl, additionalHomeBatteryDischargePower) = RecalculatePowerToControlValues(powerToControl, additionalHomeBatteryDischargePower, estimatedPowerUsage);
        }
    }

    /// <summary>
    /// Adjusts <paramref name="powerToControl"/> and <paramref name="additionalHomeBatteryDischargePower"/> 
    /// based on the <paramref name="estimatedPowerUsage"/>.
    /// </summary>
    /// <param name="powerToControl">The current power available for control before accounting for power usage.</param>
    /// <param name="additionalHomeBatteryDischargePower">The additional discharge power from the home battery before accounting for power usage.</param>
    /// <param name="estimatedPowerUsage">The estimated power consumption to be subtracted.</param>
    /// <returns>
    /// A tuple containing the updated <paramref name="powerToControl"/> and 
    /// <paramref name="additionalHomeBatteryDischargePower"/> values. 
    /// The reduction is applied first to <paramref name="additionalHomeBatteryDischargePower"/> until it reaches zero; 
    /// any remaining power usage is then subtracted from <paramref name="powerToControl"/>.
    /// </returns>
    internal (int powerToControl, int additionalHomeBatteryDischargePower) RecalculatePowerToControlValues(
        int powerToControl,
        int additionalHomeBatteryDischargePower,
        int estimatedPowerUsage)
    {
        _logger.LogTrace("{method}({powerToControl}, {additionalHomeBatteryDischargePower}, {estimatedPowerUsage})",
            nameof(RecalculatePowerToControlValues), powerToControl, additionalHomeBatteryDischargePower, estimatedPowerUsage);

        var remainingUsage = estimatedPowerUsage;
        if (remainingUsage > 0)
        {
            var dischargeReduction = Math.Min(additionalHomeBatteryDischargePower, remainingUsage);
            additionalHomeBatteryDischargePower -= dischargeReduction;
            remainingUsage -= dischargeReduction;
        }

        // Apply any remaining usage against power to control
        if (remainingUsage > 0)
        {
            powerToControl -= remainingUsage;
        }

        _logger.LogTrace("Result: powerToControl={powerToControl}, additionalHomeBatteryDischargePower={additionalHomeBatteryDischargePower}",
            powerToControl, additionalHomeBatteryDischargePower);

        return (powerToControl, additionalHomeBatteryDischargePower);
    }


    /// <param name="maxPhases">The phases a connector without automatic phase switching charges on, as target phases are
    /// only set for connectors that switch phases.</param>
    internal int CalculateEstimatedPowerUsage(DtoTargetChargingValues loadPointTargetValues, decimal estimatedCurrentUsage, int? maxPhases)
    {
        _logger.LogTrace("{method}({@loadPointTargetValues}, {estimatedCurrentUsage}, {maxPhases})", nameof(CalculateEstimatedPowerUsage), loadPointTargetValues, estimatedCurrentUsage, maxPhases);
        var voltage = loadPointTargetValues.LoadPoint.EstimatedVoltageWhileCharging ?? _settings.AverageHomeGridVoltage ?? 230m;
        var phases = loadPointTargetValues.LoadPoint.ActualPhases ?? loadPointTargetValues.TargetValues?.TargetPhases ?? maxPhases ?? 3;
        var estimatedPower = estimatedCurrentUsage * voltage * phases;
        _logger.LogTrace("Estimated power: {estimatedPower})", estimatedPower);
        return (int)estimatedPower;
    }


    internal decimal CalculateEstimatedCurrentUsage(DtoTargetChargingValues loadPoint, ConstraintValues constraintValues)
    {
        _logger.LogTrace("{method}({@loadPoint}, {@constraintValues})", nameof(CalculateEstimatedCurrentUsage), loadPoint, constraintValues);
        if (loadPoint.TargetValues == default)
        {
            return 0;
        }
        if (loadPoint.TargetValues.StopCharging)
        {
            return 0;
        }
        var actualCurrent = loadPoint.LoadPoint.ActualCurrent ?? 0m;
        var lastSetCurrent = 0m;
        if (loadPoint.LoadPoint.ManageChargingPowerByCar && loadPoint.LoadPoint.CarId != default)
        {
            var car = _settings.Cars.First(c => c.Id == loadPoint.LoadPoint.CarId.Value);
            lastSetCurrent = car.LastSetAmp.Value;
        }
        else if (loadPoint.LoadPoint.ChargingConnectorId != default)
        {
            var ocppValues = _settings.OcppConnectorStates.GetValueOrDefault(loadPoint.LoadPoint.ChargingConnectorId.Value);
            lastSetCurrent = ocppValues?.LastSetCurrent.Value ?? 0m;
        }
        var notUsedCurrent = lastSetCurrent - actualCurrent;
        if (notUsedCurrent > 1)
        {
            return actualCurrent;
        }
        var currentToSet = loadPoint.TargetValues.TargetCurrent ?? actualCurrent;
        return currentToSet;
    }

    internal TargetValues? GetTargetValue(ConstraintValues constraintValues, DtoLoadPointOverview loadpoint, int powerToSet, bool ignoreTimers, DateTimeOffset currentDate)
    {
        _logger.LogTrace("{method}({@constraintValues}, {@loadpoint}, {powerToSet}, {ignoreTimers}, {currentDate})", nameof(GetTargetValue), constraintValues, loadpoint, powerToSet, ignoreTimers, currentDate);
        if (loadpoint.IsPluggedIn != true || loadpoint.IsHome == false)
        {
            _logger.LogTrace("Loadpoint is not plugged in or not home, returning null.");
            return null;
        }

        if (constraintValues.MaxCurrent < constraintValues.MinCurrent)
        {
            _logger.LogWarning("Max current {maxCurrent} is lower than min current {minCurrent} for loadpoint {@loadpoint}. Very likely due to low configured \"Max combined charging current\" in Base Configuration.", constraintValues.MaxCurrent, constraintValues.MinCurrent, loadpoint);
            _notChargingWithExpectedPowerReasonHelper.AddLoadPointSpecificReason(loadpoint.CarId, loadpoint.ChargingConnectorId,
                new NotChargingWithExpectedPowerReasonTemplate(TranslationKeys.NotChargingReasonNotEnoughCombinedCurrent));
            return constraintValues.IsCharging == true ? new TargetValues() { StopCharging = true, } : null;
        }
        if (constraintValues.ChargeMode == ChargeModeV2.Manual)
        {
            return null;
        }
        //Allow greater state of charge than max soc if should charge because of charging schedule
        if ((constraintValues.ChargeMode == ChargeModeV2.Off)
            || (constraintValues.Soc > constraintValues.MaxSoc && !ignoreTimers))
        {
            _notChargingWithExpectedPowerReasonHelper.AddLoadPointSpecificReason(loadpoint.CarId, loadpoint.ChargingConnectorId,
                new NotChargingWithExpectedPowerReasonTemplate(TranslationKeys.NotChargingReasonChargeModeOffOrMaxSocReached));
            return constraintValues.IsCharging == true ? new TargetValues() { StopCharging = true, } : null;
        }
        if (constraintValues.IsCarFullyCharged == true)
        {
            var phasesToSet = constraintValues.PhaseSwitchingEnabled == true ? constraintValues.MaxPhases : null;
            var currentToSet = constraintValues.MaxCurrent;
            return new TargetValues()
            {
                StartCharging = true,
                TargetCurrent = currentToSet,
                TargetPhases = phasesToSet,
            };
        }
        if ((constraintValues.ChargeMode == ChargeModeV2.Auto)
            && (!(constraintValues.MinSoc > constraintValues.Soc)))
        {
            if ((!ignoreTimers) && (constraintValues.ChargeStopAllowed == true))
            {
                return constraintValues.IsCharging == true ? new TargetValues() { StopCharging = true, } : null;
            }

            var ocppValues = loadpoint.ChargingConnectorId != default
                ? _settings.OcppConnectorStates.GetValueOrDefault(loadpoint.ChargingConnectorId.Value)
                : null;
            if (constraintValues.MinPhases == default || constraintValues.MaxPhases == default)
            {
                _notChargingWithExpectedPowerReasonHelper.AddLoadPointSpecificReason(loadpoint.CarId, loadpoint.ChargingConnectorId,
                    new NotChargingWithExpectedPowerReasonTemplate(TranslationKeys.NotChargingReasonUnknownPhases));
                _logger.LogWarning("Can not handle loadpoint {@loadpoint} as minphases or maxphases is not known", loadpoint);
                return null;
            }
            if (loadpoint.EstimatedVoltageWhileCharging == default)
            {
                _notChargingWithExpectedPowerReasonHelper.AddLoadPointSpecificReason(loadpoint.CarId, loadpoint.ChargingConnectorId,
                    new NotChargingWithExpectedPowerReasonTemplate(TranslationKeys.NotChargingReasonUnknownEstimatedVoltage));
                _logger.LogWarning("Can not handle loadpoint {@loadpoint} as estimated voltage while charging is not known", loadpoint);
                return null;
            }
            var lastSetPhases = ocppValues?.LastSetPhases.Value;
            var canSwitchPhases = constraintValues.PhaseSwitchingEnabled == true && !loadpoint.ManageChargingPowerByCar;
            //While a car ramps up phase by phase the measured phase count is too low, so phase switching decisions use the phases TSC set.
            //After a restart TSC does not know the phases it set, so the measured phases are used instead of switching phases mid-charge.
            //Limited to the phases the car can use as e.g. a two phase car would otherwise never reach the three phases TSC set.
            var phasesToUse = canSwitchPhases
                ? Math.Max(Math.Min(lastSetPhases ?? loadpoint.ActualPhases ?? constraintValues.MaxPhases.Value, constraintValues.MaxPhases.Value),
                    constraintValues.MinPhases.Value)
                : loadpoint.ActualPhases ?? lastSetPhases ?? constraintValues.MaxPhases.Value;
            var currentToSet = powerToSet * (1m / (loadpoint.EstimatedVoltageWhileCharging.Value * phasesToUse));
            //Stopping to switch phases is useless if phases can not be switched
            if (canSwitchPhases)
            {
                // should reduce phases and is allowed
                if ((currentToSet < constraintValues.MinCurrent)
                    && (phasesToUse != constraintValues.MinPhases.Value)
                    && ((constraintValues.PhaseReductionAllowed == true)
                        || ignoreTimers
                        || constraintValues.IsCharging != true))
                {
                    if (constraintValues.IsCharging == true)
                    {
                        _logger.LogTrace("Stopping charging to allow phase reduction for loadpoint {@loadpoint}", loadpoint);
                        _notChargingWithExpectedPowerReasonHelper.AddLoadPointSpecificReason(loadpoint.CarId, loadpoint.ChargingConnectorId,
                            new NotChargingWithExpectedPowerReasonTemplate(TranslationKeys.NotChargingReasonWaitingPhaseSwitchCooldown)
                            {
                                ReasonEndTime = currentDate + constraintValues.PhaseSwitchCoolDownTime + _configurationWrapper.ChargingValueJobUpdateIntervall(),
                            });
                        return new() { StopCharging = true, };
                    }
                    phasesToUse = constraintValues.MinPhases.Value;
                }
                // should reduce phases but is not allowed
                else if ((currentToSet < constraintValues.MinCurrent)
                         && (phasesToUse != constraintValues.MinPhases.Value)
                         && (constraintValues.PhaseReductionAllowed != true)
                         && (!ignoreTimers)
                         && (constraintValues.IsCharging == true)
                         && (constraintValues.ChargeStopAllowedAt == default))
                {
                    _logger.LogTrace("Loadpoint {@loadpoint} is not charging with expected power as it should reduce phases but is not allowed to do so.", loadpoint);
                    _notChargingWithExpectedPowerReasonHelper.AddLoadPointSpecificReason(loadpoint.CarId, loadpoint.ChargingConnectorId,
                        new NotChargingWithExpectedPowerReasonTemplate(TranslationKeys.NotChargingReasonWaitingPhaseReduction)
                        {
                            ReasonEndTime = constraintValues.PhaseReductionAllowedAt + _configurationWrapper.ChargingValueJobUpdateIntervall(),
                        });
                }
                // should increase phases and is allowed
                else if ((currentToSet > constraintValues.MaxCurrent)
                         && (phasesToUse != constraintValues.MaxPhases.Value)
                         && ((constraintValues.PhaseIncreaseAllowed == true)
                             || ignoreTimers
                             || constraintValues.IsCharging != true))
                {
                    if (constraintValues.IsCharging == true)
                    {
                        _logger.LogTrace("Stopping charging to allow phase increase for loadpoint {@loadpoint}", loadpoint);
                        _notChargingWithExpectedPowerReasonHelper.AddLoadPointSpecificReason(loadpoint.CarId, loadpoint.ChargingConnectorId,
                            new NotChargingWithExpectedPowerReasonTemplate(TranslationKeys.NotChargingReasonWaitingPhaseSwitchCooldown)
                            {
                                ReasonEndTime = currentDate + constraintValues.PhaseSwitchCoolDownTime + _configurationWrapper.ChargingValueJobUpdateIntervall(),
                            });
                        return new() { StopCharging = true, };
                    }
                    phasesToUse = constraintValues.MaxPhases.Value;
                }
                // should increase phases but is not allowed
                else if ((currentToSet > constraintValues.MaxCurrent)
                         && (phasesToUse != constraintValues.MaxPhases.Value)
                         && (constraintValues.PhaseIncreaseAllowed != true)
                         && (!ignoreTimers)
                         && (constraintValues.IsCharging == true))
                {
                    _logger.LogTrace("Loadpoint {@loadpoint} is not charging with expected power as it should increase phases but is not allowed to do so.", loadpoint);
                    _notChargingWithExpectedPowerReasonHelper.AddLoadPointSpecificReason(loadpoint.CarId, loadpoint.ChargingConnectorId,
                        new NotChargingWithExpectedPowerReasonTemplate(TranslationKeys.NotChargingReasonWaitingPhaseIncrease)
                        {
                            ReasonEndTime = constraintValues.PhaseIncreaseAllowedAt + _configurationWrapper.ChargingValueJobUpdateIntervall(),
                        });
                }
            }
            //recalculate current to set based on phases to use
            currentToSet = powerToSet * (1m / (loadpoint.EstimatedVoltageWhileCharging.Value * phasesToUse));

            if (currentToSet < constraintValues.MinCurrent)
            {
                _logger.LogTrace("Increase current to set from {oldCurrentToSet} as is below min current of {newCurrentToSet}", currentToSet, constraintValues.MinCurrent);
                currentToSet = constraintValues.MinCurrent.Value;
            }
            else if (currentToSet > constraintValues.MaxCurrent)
            {
                _logger.LogTrace("Decrease current to set from {oldCurrentToSet} as is above max current of {newCurrentToSet}.", currentToSet, constraintValues.MaxCurrent);
                currentToSet = constraintValues.MaxCurrent.Value;
            }

            if ((constraintValues.ChargeStopAllowedAt != default)
                && (constraintValues.IsCharging == true)
                && (!ignoreTimers))
            {
                _notChargingWithExpectedPowerReasonHelper.AddLoadPointSpecificReason(loadpoint.CarId, loadpoint.ChargingConnectorId,
                    new NotChargingWithExpectedPowerReasonTemplate(TranslationKeys.NotChargingReasonWaitingChargeStop)
                    {
                        ReasonEndTime = constraintValues.ChargeStopAllowedAt + _configurationWrapper.ChargingValueJobUpdateIntervall(),
                    });
            }

            if (constraintValues.IsCharging != true)
            {
                //Should be able to start charging if reason is charging schedule
                if (constraintValues.Soc >= constraintValues.MaxSoc && !ignoreTimers)
                {
                    _notChargingWithExpectedPowerReasonHelper.AddLoadPointSpecificReason(loadpoint.CarId, loadpoint.ChargingConnectorId,
                        new NotChargingWithExpectedPowerReasonTemplate(TranslationKeys.NotChargingReasonMaxSocReached));
                    return null;
                }
                if (_carChargeRestartHysteresis.PreventsChargeStart(constraintValues.Soc, constraintValues.CarSocLimit))
                {
                    _notChargingWithExpectedPowerReasonHelper.AddLoadPointSpecificReason(loadpoint.CarId, loadpoint.ChargingConnectorId,
                        new NotChargingWithExpectedPowerReasonTemplate(TranslationKeys.NotChargingReasonCarSideSocLimitReached, _carChargeRestartHysteresis.Percent));
                    return null;
                }
                if (constraintValues.IsCarFullyCharged == true
                    && !loadpoint.ManageChargingPowerByCar)
                {
                    _notChargingWithExpectedPowerReasonHelper.AddLoadPointSpecificReason(loadpoint.CarId, loadpoint.ChargingConnectorId,
                        new NotChargingWithExpectedPowerReasonTemplate(TranslationKeys.NotChargingReasonStoppedByCar));
                    return null;
                }
                if ((constraintValues.ChargeStartAllowed != true) && (!ignoreTimers))
                {
                    if (constraintValues.ChargeStartAllowedAt != default)
                    {
                        _notChargingWithExpectedPowerReasonHelper.AddLoadPointSpecificReason(loadpoint.CarId, loadpoint.ChargingConnectorId,
                            new NotChargingWithExpectedPowerReasonTemplate(TranslationKeys.NotChargingReasonWaitingChargeStart)
                            {
                                ReasonEndTime = constraintValues.ChargeStartAllowedAt + _configurationWrapper.ChargingValueJobUpdateIntervall(),
                            });
                    }
                    return null;
                }
                if ((constraintValues.PhaseSwitchingEnabled == true)
                    && (constraintValues.LastIsChargingChange > (currentDate - constraintValues.PhaseSwitchCoolDownTime)))
                {
                    _logger.LogTrace("Waitingcool down time of {coolDownTime} before starting to charge", loadpoint);
                        _notChargingWithExpectedPowerReasonHelper.AddLoadPointSpecificReason(loadpoint.CarId, loadpoint.ChargingConnectorId,
                            new NotChargingWithExpectedPowerReasonTemplate(TranslationKeys.NotChargingReasonWaitingPhaseSwitchCooldown)
                            {
                                ReasonEndTime = constraintValues.LastIsChargingChange + constraintValues.PhaseSwitchCoolDownTime + _configurationWrapper.ChargingValueJobUpdateIntervall(),
                            });
                    return null;
                }

                return new()
                {
                    StartCharging = true,
                    TargetCurrent = currentToSet,
                    TargetPhases = constraintValues.PhaseSwitchingEnabled == true ? phasesToUse : null,
                };
            }
            return new()
            {
                TargetCurrent = currentToSet,
                TargetPhases = constraintValues.PhaseSwitchingEnabled == true ? phasesToUse : null,
            };

        }
        if ((constraintValues.ChargeMode == ChargeModeV2.MaxPower)
            || (constraintValues.MinSoc > constraintValues.Soc))
        {
            // Check for maximum SOC reached is already done above, so we can skip it here
            if ((constraintValues.IsCharging == false)
                && _carChargeRestartHysteresis.PreventsChargeStart(constraintValues.Soc, constraintValues.CarSocLimit))
            {
                return null;
            }
            //stop charging to allow phase switching
            if (constraintValues.IsCharging == true
                && loadpoint.ChargingConnectorId != default
                && constraintValues.PhaseSwitchingEnabled == true
                && loadpoint.ActualPhases != constraintValues.MaxPhases
                && constraintValues.PhaseSwitchingEnabled == true
                && !loadpoint.ManageChargingPowerByCar)
            {
                var ocppValues = _settings.OcppConnectorStates.GetValueOrDefault(loadpoint.ChargingConnectorId.Value);
                if (ocppValues != default && ocppValues.LastSetPhases.Value != constraintValues.MaxPhases)
                {
                    return new TargetValues() { StopCharging = true };
                }
            }
            return new TargetValues()
            {
                StartCharging = constraintValues.IsCharging != true,
                TargetCurrent = constraintValues.MaxCurrent,
                //Connectors without automatic phase switching might reject a number of phases.
                TargetPhases = constraintValues.PhaseSwitchingEnabled == true ? constraintValues.MaxPhases : null,
            };
        }
        return null;
    }

    internal async Task<ConstraintValues> GetConstraintValues(int? carId, int? connectorId, bool useCarToManageChargingSpeed,
        DateTimeOffset currentDate, decimal maxCombinedCurrent, CancellationToken cancellationToken)
    {
        _logger.LogTrace("{method}({carId}, {connectorId}, {useCarToManageChargingSpeed}, {currentDate}, {maxCombinedCurrent})",
            nameof(GetConstraintValues), carId, connectorId, useCarToManageChargingSpeed, currentDate, maxCombinedCurrent);
        var timeSpanUntilSwitchOn = _configurationWrapper.TimespanUntilSwitchOn();
        var timeSpanUntilSwitchOff = _configurationWrapper.TimespanUntilSwitchOff();
        var constraintValues = new ConstraintValues();
        if (carId != default)
        {
            var carConfigValues = await _context.Cars
                .Where(c => c.Id == carId.Value)
                .Select(c => new
                {
                    c.MinimumAmpere,
                    c.MaximumAmpere,
                    c.ChargeMode,
                    c.MaximumSoc,
                    c.MinimumSoc,
                    c.CarType,
                    c.MaximumPhases,
                })
                .FirstAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            constraintValues.MaxCurrent = carConfigValues.MaximumAmpere;
            constraintValues.ChargeMode = carConfigValues.ChargeMode;
            var car = _settings.Cars.First(c => c.Id == carId);
            constraintValues.MinCurrent = carConfigValues.MinimumAmpere;
            if (carConfigValues.CarType == CarType.Tesla)
            {
                constraintValues.MinPhases = car.ActualPhases;
                constraintValues.MaxPhases = car.ActualPhases;
            }
            else
            {
                constraintValues.MaxPhases = carConfigValues.MaximumPhases;
            }
            constraintValues.MaxSoc = carConfigValues.MaximumSoc;
            constraintValues.MinSoc = carConfigValues.MinimumSoc;
            constraintValues.CarSocLimit = car.SocLimit.Value;
            constraintValues.Soc = car.SoC.Value;
            if (useCarToManageChargingSpeed)
            {
                DateTimeOffset? chargeStartAllowedAt = null;
                constraintValues.ChargeStartAllowed = (car.ShouldStartCharging.Value == true)
                                                      && IsTimeStampedValueRelevant(car.ShouldStartCharging, currentDate, timeSpanUntilSwitchOn,
                                                          out chargeStartAllowedAt);
                constraintValues.ChargeStartAllowedAt = chargeStartAllowedAt;
                DateTimeOffset? chargeStopAllowedAt = null;
                constraintValues.ChargeStopAllowed = (car.ShouldStopCharging.Value == true)
                                                     && IsTimeStampedValueRelevant(car.ShouldStopCharging, currentDate, timeSpanUntilSwitchOff,
                                                         out chargeStopAllowedAt);
                constraintValues.ChargeStopAllowedAt = chargeStopAllowedAt;
                constraintValues.IsCharging = car.IsCharging.Value == true;
            }
        }

        // ReSharper disable once InvertIf
        if (connectorId != default)
        {
            var chargingConnectorConfigValues = await _context.OcppChargingStationConnectors
                .Where(c => c.Id == connectorId.Value)
                .Select(c => new
                {
                    c.MinCurrent,
                    c.MaxCurrent,
                    c.ConnectedPhasesCount,
                    c.AutoSwitchBetween1And3PhasesEnabled,
                    c.ChargeMode,
                    c.PhaseSwitchCoolDownTimeSeconds,
                })
                .FirstAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            if (constraintValues.MinCurrent == default)
            {
                constraintValues.MinCurrent = chargingConnectorConfigValues.MinCurrent;
            }
            else if ((!useCarToManageChargingSpeed) && (chargingConnectorConfigValues.MinCurrent > constraintValues.MinCurrent))
            {
                constraintValues.MinCurrent = chargingConnectorConfigValues.MinCurrent;
            }

            if (constraintValues.MaxCurrent == default || chargingConnectorConfigValues.MaxCurrent < constraintValues.MaxCurrent)
            {
                constraintValues.MaxCurrent = chargingConnectorConfigValues.MaxCurrent;
            }

            constraintValues.PhaseSwitchingEnabled = chargingConnectorConfigValues.AutoSwitchBetween1And3PhasesEnabled;
            // ReSharper disable once ConvertIfStatementToNullCoalescingAssignment
            if (constraintValues.MaxPhases == default || constraintValues.MaxPhases > chargingConnectorConfigValues.ConnectedPhasesCount)
            {
                constraintValues.MaxPhases = chargingConnectorConfigValues.ConnectedPhasesCount;
            }
            //needs to be after max phases setting as sets min phases based on max phases
            // ReSharper disable once ConvertIfStatementToNullCoalescingAssignment
            if (constraintValues.MinPhases == default)
            {
                constraintValues.MinPhases = chargingConnectorConfigValues.AutoSwitchBetween1And3PhasesEnabled
                    ? 1
                    : constraintValues.MaxPhases;
            }

            if (constraintValues.ChargeMode == default)
            {
                constraintValues.ChargeMode = chargingConnectorConfigValues.ChargeMode;
            }
            constraintValues.PhaseSwitchCoolDownTime = chargingConnectorConfigValues.PhaseSwitchCoolDownTimeSeconds == default
                ? null
                : TimeSpan.FromSeconds(chargingConnectorConfigValues.PhaseSwitchCoolDownTimeSeconds.Value);
            var ocppValues = _settings.OcppConnectorStates.GetValueOrDefault(connectorId.Value);
            constraintValues.LastIsChargingChange = ocppValues?.IsCharging.LastChanged;
            if ((ocppValues?.IsCarFullyCharged.Value == true) && (!useCarToManageChargingSpeed))
            {
                _logger.LogTrace("Car for loadpoint (CarId: {carId}, ConnectorId: {connectorId}) is detected as fully charged {@isCarFullyCharged}", carId, connectorId, ocppValues.IsCarFullyCharged);
                constraintValues.IsCarFullyCharged = true;
            }
            if ((ocppValues != default) && (!useCarToManageChargingSpeed))
            {
                constraintValues.IsCharging = ocppValues.IsCharging.Value;
                DateTimeOffset? chargeStartAllowedAt = null;
                constraintValues.ChargeStartAllowed = (ocppValues.ShouldStartCharging.Value == true)
                                                      && IsTimeStampedValueRelevant(ocppValues.ShouldStartCharging, currentDate, timeSpanUntilSwitchOn,
                                                          out chargeStartAllowedAt);
                constraintValues.ChargeStartAllowedAt = chargeStartAllowedAt;
                DateTimeOffset? chargeStopAllowedAt = null;
                constraintValues.ChargeStopAllowed = (ocppValues.ShouldStopCharging.Value == true)
                                                     && IsTimeStampedValueRelevant(ocppValues.ShouldStopCharging, currentDate, timeSpanUntilSwitchOff,
                                                         out chargeStopAllowedAt);
                constraintValues.ChargeStopAllowedAt = chargeStopAllowedAt;
                if (constraintValues.MaxCurrent < constraintValues.MinCurrent)
                {
                    constraintValues.MinCurrent = constraintValues.MaxCurrent;
                }

                if (chargingConnectorConfigValues.AutoSwitchBetween1And3PhasesEnabled)
                {
                    _logger.LogTrace("Set auto phase switching timers.");
                    DateTimeOffset? phaseReductionAllowedBasedOnThreePhaseHandling;
                    _logger.LogTrace("Starting phase reduction check for connector {connectorId}", connectorId);
                    _logger.LogTrace("Initial values - currentDate: {currentDate}, timeSpanUntilSwitchOff: {timeSpanUntilSwitchOff}", currentDate, timeSpanUntilSwitchOff);
                    _logger.LogTrace("CanHandlePowerOnOnePhase: {@canHandlePowerOnOnePhase}", ocppValues.CanHandlePowerOnOnePhase);
                    _logger.LogTrace("CanHandlePowerOnThreePhase: {@canHandlePowerOnThreePhase}", ocppValues.CanHandlePowerOnThreePhase);

                    var phaseReductionOnePhaseResult = IsTimeStampedValueRelevantAndFullFilled(ocppValues.CanHandlePowerOnOnePhase, currentDate, timeSpanUntilSwitchOff, true,
                        out var phaseReductionAllowedBasedOnOnePhaseHandling);
                    _logger.LogTrace("Phase reduction one phase handling result: {result}, relevantAt: {relevantAt}",
                        phaseReductionOnePhaseResult, phaseReductionAllowedBasedOnOnePhaseHandling);

                    var phaseReductionThreePhaseResult = IsTimeStampedValueRelevantAndFullFilled(ocppValues.CanHandlePowerOnThreePhase, currentDate, timeSpanUntilSwitchOff, false,
                        out phaseReductionAllowedBasedOnThreePhaseHandling);
                    _logger.LogTrace("Phase reduction three phase handling result: {result}, relevantAt: {relevantAt}",
                        phaseReductionThreePhaseResult, phaseReductionAllowedBasedOnThreePhaseHandling);

                    constraintValues.PhaseReductionAllowed = phaseReductionOnePhaseResult && phaseReductionThreePhaseResult;
                    _logger.LogTrace("Phase reduction allowed: {phaseReductionAllowed}", constraintValues.PhaseReductionAllowed);

                    if ((constraintValues.PhaseReductionAllowed != true)
                        && (phaseReductionAllowedBasedOnOnePhaseHandling != default)
                        && (phaseReductionAllowedBasedOnThreePhaseHandling != default))
                    {
                        _logger.LogTrace("Phase reduction not allowed, calculating PhaseReductionAllowedAt");
                        _logger.LogTrace("OnePhaseHandling date: {onePhase}, ThreePhaseHandling date: {threePhase}",
                            phaseReductionAllowedBasedOnOnePhaseHandling, phaseReductionAllowedBasedOnThreePhaseHandling);

                        constraintValues.PhaseReductionAllowedAt = phaseReductionAllowedBasedOnOnePhaseHandling > phaseReductionAllowedBasedOnThreePhaseHandling
                            ? phaseReductionAllowedBasedOnOnePhaseHandling
                            : phaseReductionAllowedBasedOnThreePhaseHandling;

                        _logger.LogTrace("Setting phase reduction allowed at value for ocppConnector {connectorId} to {phaseReductionAllowedAt}",
                            connectorId, constraintValues.PhaseReductionAllowedAt);
                    }
                    else
                    {
                        _logger.LogTrace("Skipping PhaseReductionAllowedAt calculation - PhaseReductionAllowed: {allowed}, OnePhaseDate: {onePhase}, ThreePhaseDate: {threePhase}",
                            constraintValues.PhaseReductionAllowed, phaseReductionAllowedBasedOnOnePhaseHandling, phaseReductionAllowedBasedOnThreePhaseHandling);
                    }

                    // Phase Increase Logic
                    DateTimeOffset? phaseIncreaseAllowedBasedOnThreePhaseHandling;
                    _logger.LogTrace("Starting phase increase check for connector {connectorId}", connectorId);

                    var phaseIncreaseOnePhaseResult = IsTimeStampedValueRelevantAndFullFilled(ocppValues.CanHandlePowerOnOnePhase, currentDate, timeSpanUntilSwitchOn, false,
                        out var phaseIncreaseAllowedBasedOnOnePhaseHandling);
                    _logger.LogTrace("Phase increase one phase handling result: {result}, relevantAt: {relevantAt}",
                        phaseIncreaseOnePhaseResult, phaseIncreaseAllowedBasedOnOnePhaseHandling);

                    var phaseIncreaseThreePhaseResult = IsTimeStampedValueRelevantAndFullFilled(ocppValues.CanHandlePowerOnThreePhase, currentDate, timeSpanUntilSwitchOn, true,
                        out phaseIncreaseAllowedBasedOnThreePhaseHandling);
                    _logger.LogTrace("Phase increase three phase handling result: {result}, relevantAt: {relevantAt}",
                        phaseIncreaseThreePhaseResult, phaseIncreaseAllowedBasedOnThreePhaseHandling);

                    constraintValues.PhaseIncreaseAllowed = phaseIncreaseOnePhaseResult && phaseIncreaseThreePhaseResult;
                    _logger.LogTrace("Phase increase allowed: {phaseIncreaseAllowed}", constraintValues.PhaseIncreaseAllowed);

                    if ((constraintValues.PhaseIncreaseAllowed != true)
                        && (phaseIncreaseAllowedBasedOnOnePhaseHandling != default)
                        && (phaseIncreaseAllowedBasedOnThreePhaseHandling != default))
                    {
                        _logger.LogTrace("Phase increase not allowed, calculating PhaseIncreaseAllowedAt");
                        _logger.LogTrace("OnePhaseHandling date: {onePhase}, ThreePhaseHandling date: {threePhase}",
                            phaseIncreaseAllowedBasedOnOnePhaseHandling, phaseIncreaseAllowedBasedOnThreePhaseHandling);

                        constraintValues.PhaseIncreaseAllowedAt = phaseIncreaseAllowedBasedOnOnePhaseHandling > phaseIncreaseAllowedBasedOnThreePhaseHandling
                            ? phaseIncreaseAllowedBasedOnOnePhaseHandling
                            : phaseIncreaseAllowedBasedOnThreePhaseHandling;

                        _logger.LogTrace("Setting phase increase allowed at value for ocppConnector {connectorId} to {phaseIncreaseAllowedAt}",
                            connectorId, constraintValues.PhaseIncreaseAllowedAt);
                    }
                    else
                    {
                        _logger.LogTrace("Skipping PhaseIncreaseAllowedAt calculation - PhaseIncreaseAllowed: {allowed}, OnePhaseDate: {onePhase}, ThreePhaseDate: {threePhase}",
                            constraintValues.PhaseIncreaseAllowed, phaseIncreaseAllowedBasedOnOnePhaseHandling, phaseIncreaseAllowedBasedOnThreePhaseHandling);
                    }
                }
                else
                {
                    constraintValues.PhaseReductionAllowed = false;
                    constraintValues.PhaseIncreaseAllowed = false;
                }
            }

        }

        if (useCarToManageChargingSpeed)
        {
            constraintValues.PhaseReductionAllowed = false;
            constraintValues.PhaseIncreaseAllowed = false;
        }

        if (constraintValues.MaxPhases == constraintValues.MinPhases)
        {
            constraintValues.PhaseReductionAllowed = false;
            constraintValues.PhaseIncreaseAllowed = false;
        }

        if (constraintValues.MaxCurrent > maxCombinedCurrent)
        {
            constraintValues.MaxCurrent = (int)maxCombinedCurrent;
        }
        return constraintValues;
    }

    internal bool IsTimeStampedValueRelevantAndFullFilled<T>(DtoTimeStampedValue<T> timeStampedValue, DateTimeOffset currentDate,
        TimeSpan timeSpanUntilIsRelevant, T comparator, out DateTimeOffset? relevantAt)
    {
        _logger.LogTrace("{method}({@timeStampedValue}, {currentDate}, {timeSpanUntilIsRelevant}, {comparator})",
            nameof(IsTimeStampedValueRelevantAndFullFilled), timeStampedValue, currentDate, timeSpanUntilIsRelevant, comparator);

        var isValueRelevant = IsTimeStampedValueRelevant(timeStampedValue, currentDate, timeSpanUntilIsRelevant, out relevantAt);
        _logger.LogTrace("IsTimeStampedValueRelevant returned: {isValueRelevant}, relevantAt: {relevantAt}", isValueRelevant, relevantAt);

        var valuesEqual = EqualityComparer<T>.Default.Equals(timeStampedValue.Value, comparator);
        _logger.LogTrace("Value comparison - timeStampedValue.Value: {value}, comparator: {comparator}, equals: {equals}",
            timeStampedValue.Value, comparator, valuesEqual);

        var result = isValueRelevant && valuesEqual;
        _logger.LogTrace("IsTimeStampedValueRelevantAndFullFilled final result: {result}", result);

        return result;
    }

    private bool IsTimeStampedValueRelevant<T>(DtoTimeStampedValue<T> timeStampedValue, DateTimeOffset currentDate,
        TimeSpan timeSpanUntilIsRelevant, out DateTimeOffset? relevantAt)
    {
        _logger.LogTrace("{method}({@timeStampedValue}, {currentDate}, {timespanUntilIsRelevant})",
            nameof(IsTimeStampedValueRelevant), timeStampedValue, currentDate, timeSpanUntilIsRelevant);

        relevantAt = null;

        if (timeStampedValue.LastChanged == default)
        {
            _logger.LogTrace("No last changed time set for timestamped value (LastChanged is default), assuming it is relevant.");
            return true; // If no last changed time is set, we assume it is relevant as it might never change when the value is true since startup
        }

        var thresholdDate = currentDate - timeSpanUntilIsRelevant;
        _logger.LogTrace("Calculating relevance - LastChanged: {lastChanged}, currentDate: {currentDate}, threshold: {threshold}",
            timeStampedValue.LastChanged, currentDate, thresholdDate);

        var isRelevant = timeStampedValue.LastChanged < thresholdDate;

        if (!isRelevant)
        {
            _logger.LogTrace("TimeStampedValue is not relevant yet (LastChanged >= threshold)");
            relevantAt = timeStampedValue.LastChanged.Value.Add(timeSpanUntilIsRelevant);
            _logger.LogTrace("Calculated relevantAt: {relevantAt} (LastChanged + timeSpan)", relevantAt);
        }
        else
        {
            _logger.LogTrace("Time stamped value is relevant (LastChanged < threshold)");
        }

        _logger.LogTrace("IsTimeStampedValueRelevant returning: {isRelevant}", isRelevant);
        return isRelevant;
    }
}
