using TeslaSolarCharger.Model.Contracts;
using TeslaSolarCharger.Server.Dtos.ChargingServiceV2;
using TeslaSolarCharger.Server.Helper.Contracts;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Contracts;
using TeslaSolarCharger.Shared.Enums;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos.Contracts;
using TeslaSolarCharger.Shared.Dtos.Home;
using TeslaSolarCharger.Shared.Localization;
using TeslaSolarCharger.Shared.Resources.Contracts;

namespace TeslaSolarCharger.Server.Services;

public class PowerToControlCalculationService : IPowerToControlCalculationService
{
    private readonly ILogger<PowerToControlCalculationService> _logger;
    private readonly ITeslaSolarChargerContext _context;
    private readonly ISettings _settings;
    private readonly IConfigurationWrapper _configurationWrapper;
    private readonly IConstants _constants;
    private readonly INotChargingWithExpectedPowerReasonHelper _notChargingWithExpectedPowerReasonHelper;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly IGenericValueService _genericValueService;

    public PowerToControlCalculationService(ILogger<PowerToControlCalculationService> logger,
        ITeslaSolarChargerContext context,
        ISettings settings,
        IConfigurationWrapper configurationWrapper,
        IConstants constants,
        INotChargingWithExpectedPowerReasonHelper notChargingWithExpectedPowerReasonHelper,
        IDateTimeProvider dateTimeProvider,
        IGenericValueService genericValueService)
    {
        _logger = logger;
        _context = context;
        _settings = settings;
        _configurationWrapper = configurationWrapper;
        _constants = constants;
        _notChargingWithExpectedPowerReasonHelper = notChargingWithExpectedPowerReasonHelper;
        _dateTimeProvider = dateTimeProvider;
        _genericValueService = genericValueService;
    }

    public int CalculatePowerToControl(List<DtoLoadPointWithCurrentChargingValues> chargingLoadPoints)
    {
        _logger.LogTrace("{method}()", nameof(CalculatePowerToControl));
        var availablePowerSources = new DtoAvailablePowerSources()
        {
            InverterPowerAvailable = _settings.InverterPower != default,
            GridPowerAvailable = _settings.Overage != default,
            HomeBatteryPowerAvailable = _settings.HomeBatteryPower != default && _settings.HomeBatterySoc != default,
        };
        if (availablePowerSources.InverterPowerAvailable || availablePowerSources.GridPowerAvailable || availablePowerSources.HomeBatteryPowerAvailable)
        {
            var pvValuesAge = _settings.LastPvValueUpdate;
            //The fallback below hands the cars their own charging power. That bridges a few seconds until fresh values
            //arrive, but with values that stopped updating it would keep the cars charging forever.
            if (AreSolarValuesTooOld(_dateTimeProvider.DateTimeOffSetUtcNow() - pvValuesAge))
            {
                _logger.LogWarning("Use 0W as power to control as solar values are too old {pvValuesAge}", pvValuesAge);
                _notChargingWithExpectedPowerReasonHelper.AddGenericReason(new(TranslationKeys.NotChargingReasonSolarValuesTooOld));
                return 0;
            }
            foreach (var chargingLoadPoint in chargingLoadPoints)
            {
                if (HasTooLateChanges(chargingLoadPoint, pvValuesAge, pvValuesAge))
                {
                    var dummyPower = chargingLoadPoints.Sum(c => c.ChargingPower);
                    _logger.LogWarning("Use {dummyPower}W as power to control due to too old solar values {pvValuesAge}", dummyPower, pvValuesAge);
                    _notChargingWithExpectedPowerReasonHelper.AddGenericReason(new(TranslationKeys.NotChargingReasonSolarValuesTooOld));
                    return dummyPower;
                }
            }
        }

        var buffer = _configurationWrapper.PowerBuffer();
        _logger.LogDebug("Adding powerbuffer {powerbuffer}", buffer);
        if (buffer != 0)
        {
            _notChargingWithExpectedPowerReasonHelper.AddGenericReason(new NotChargingWithExpectedPowerReasonTemplate(buffer > 0 ? TranslationKeys.NotChargingReasonPowerBufferDecreased : TranslationKeys.NotChargingReasonPowerBufferIncreased, buffer));
        }
        var averagedOverage = _settings.Overage ?? _constants.DefaultOverage;
        _logger.LogDebug("Averaged overage {averagedOverage}", averagedOverage);

        var currentChargingPower = chargingLoadPoints.Select(l => l.ChargingPower).Sum();
        if (!availablePowerSources.GridPowerAvailable
            && availablePowerSources.InverterPowerAvailable)
        {
            _logger.LogDebug("Using Inverter power {inverterPower} minus current combined charging power {chargingPowerAtHome} as overage",
                _settings.InverterPower, currentChargingPower);
            if (_settings.InverterPower == default)
            {
                _logger.LogWarning("Inverter power is not available, can not calculate power to control.");
                return 0;
            }
            averagedOverage = _settings.InverterPower.Value - currentChargingPower;
        }
        var overage = averagedOverage - buffer;
        _logger.LogDebug("Calculated overage {overage} after subtracting power buffer ({buffer})", overage, buffer);
        if (availablePowerSources.HomeBatteryPowerAvailable)
        {
            overage = AddHomeBatteryStateToPowerCalculation(overage, _notChargingWithExpectedPowerReasonHelper);
        }
        return overage + currentChargingPower;
    }

    /// <summary>
    /// The solar values are too old when they were not updated for three runs while at least one device is configured.
    /// Every configured device (REST, Modbus, MQTT and templates) is in the value registry, the fake device is not configured.
    /// </summary>
    public bool AreSolarValuesTooOld(TimeSpan pvValueUpdateAge)
    {
        return pvValueUpdateAge > _configurationWrapper.PvValueJobUpdateIntervall() * 3
               && _genericValueService
                   .GetAllByPredicate(v => v.SourceValueKey.ConfigurationType != ConfigurationType.FakeSolarValue)
                   .Count > 0;
    }

    public bool HasTooLateChanges(DtoLoadPointWithCurrentChargingValues chargingLoadPoint, DateTimeOffset earliestAmpChange,
    DateTimeOffset earliestPlugin)
    {
        _logger.LogTrace("{method}(({carId}, {connectorId}), {earliestAmpChange}, {earliestPlugin})",
            nameof(HasTooLateChanges), chargingLoadPoint.CarId, chargingLoadPoint.ChargingConnectorId, earliestAmpChange, earliestPlugin);
        if (chargingLoadPoint.CarId != default)
        {
            var car = _settings.Cars.First(c => c.Id == chargingLoadPoint.CarId.Value);
            var lastAmpChange = car.LastSetAmp.LastChanged;
            if (lastAmpChange > earliestAmpChange)
            {
                _logger.LogTrace("Car {carId}'s last amp change {lastAmpChange} is newer than {skipValueChanges}.", chargingLoadPoint.CarId, car.LastSetAmp.LastChanged, earliestAmpChange);
                return true;
            }

            var lastPlugIn = car.PluggedIn.LastChanged;
            if ((car.PluggedIn.Value == true) && (lastPlugIn > earliestPlugin) && (car.ChargerRequestedCurrent.Value > car.ChargerActualCurrent.Value))
            {
                _logger.LogTrace("Car {carId} was plugged in after {earliestPlugIn}.", chargingLoadPoint.CarId, earliestPlugin);
                return true;
            }
        }

        if (chargingLoadPoint.ChargingConnectorId != default)
        {
            var connectorState = _settings.OcppConnectorStates.GetValueOrDefault(chargingLoadPoint.ChargingConnectorId.Value);
            if (connectorState != default)
            {
                if (connectorState.LastSetCurrent.LastChanged > earliestAmpChange)
                {
                    _logger.LogTrace("Charging Connector {chargingConnectorId}'s last amp change {lastAmpChange} is newer than {skipValueChanges}.", chargingLoadPoint.ChargingConnectorId, connectorState.LastSetCurrent.LastChanged, earliestAmpChange);
                    return true;
                }

                if (connectorState.IsPluggedIn.Value
                    && (connectorState.IsPluggedIn.LastChanged > earliestPlugin)
                    && (connectorState.ChargingCurrent.Value > 0)
                    && (connectorState.ChargingCurrent.Value < connectorState.LastSetCurrent.Value))
                {
                    _logger.LogTrace("Charging Connector {chargingConnectorId} was plugged in after {earliestPlugin}.", chargingLoadPoint.ChargingConnectorId, earliestPlugin);
                    return true;
                }
            }
        }

        return false;
    }

    private int AddHomeBatteryStateToPowerCalculation(int overage,
        INotChargingWithExpectedPowerReasonHelper notChargingWithExpectedPowerReasonHelper)
    {
        var homeBatteryMinSoc = _configurationWrapper.HomeBatteryMinSoc();
        _logger.LogDebug("Home battery min soc: {homeBatteryMinSoc}", homeBatteryMinSoc);
        var homeBatteryMaxChargingPower = _configurationWrapper.HomeBatteryChargingPower();
        _logger.LogDebug("Home battery should charging power: {homeBatteryMaxChargingPower}", homeBatteryMaxChargingPower);
        if (homeBatteryMinSoc == default || homeBatteryMaxChargingPower == default)
        {
            return overage;
        }
        var batteryMinChargingPower = GetBatteryTargetChargingPower(homeBatteryMinSoc, notChargingWithExpectedPowerReasonHelper);
        var actualHomeBatterySoc = _settings.HomeBatterySoc;
        _logger.LogDebug("Home battery actual soc: {actualHomeBatterySoc}", actualHomeBatterySoc);
        var actualHomeBatteryPower = _settings.HomeBatteryPower;
        _logger.LogDebug("Home battery actual power: {actualHomeBatteryPower}", actualHomeBatteryPower);
        if (actualHomeBatteryPower == default)
        {
            return overage;
        }
        var overageToIncrease = actualHomeBatteryPower.Value - batteryMinChargingPower;
        overage += overageToIncrease;
        var inverterAcOverload = (_configurationWrapper.MaxInverterAcPower() - _settings.InverterPower) * (-1);
        if (inverterAcOverload > 0)
        {
            _logger.LogDebug("As inverter power is higher than max inverter AC power, overage is reduced by overload");
            overage -= (inverterAcOverload.Value - batteryMinChargingPower);
        }
        return overage;
    }

    public int GetBatteryTargetChargingPower()
    {
        _logger.LogTrace("{method}()", nameof(GetBatteryTargetChargingPower));
        return GetBatteryTargetChargingPower(_configurationWrapper.HomeBatteryMinSoc(), null);
    }

    /// <summary>
    /// Shared core for the public no-reason overload and the internal call from
    /// <see cref="AddHomeBatteryStateToPowerCalculation"/>: both just need "reserve the home battery charging power
    /// while its SoC is below minSoc", the only difference being whether a not-charging reason should be recorded.
    /// </summary>
    private int GetBatteryTargetChargingPower(int? minSoc,
        INotChargingWithExpectedPowerReasonHelper? notChargingWithExpectedPowerReasonHelper)
    {
        var actualHomeBatterySoc = _settings.HomeBatterySoc;
        var homeBatteryMaxChargingPower = _configurationWrapper.HomeBatteryChargingPower();
        if (actualHomeBatterySoc < minSoc)
        {
            notChargingWithExpectedPowerReasonHelper?.AddGenericReason(
                new NotChargingWithExpectedPowerReasonTemplate(TranslationKeys.NotChargingReasonReservedForHomeBattery,
                    homeBatteryMaxChargingPower ?? 0,
                    actualHomeBatterySoc,
                    minSoc));
            return homeBatteryMaxChargingPower ?? 0;
        }

        return 0;
    }
}
