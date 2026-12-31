using Microsoft.EntityFrameworkCore;
using TeslaSolarCharger.Model.Contracts;
using TeslaSolarCharger.Server.Resources.PossibleIssues.Contracts;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Server.SignalR.Notifiers.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos.Contracts;
using TeslaSolarCharger.Shared.Dtos.Home;
using TeslaSolarCharger.Shared.Dtos.Settings;
using TeslaSolarCharger.Shared.Enums;
using TeslaSolarCharger.Shared.Helper.Contracts;
using TeslaSolarCharger.Shared.SignalRClients;

namespace TeslaSolarCharger.Server.Services;

public class LoadPointManagementService : ILoadPointManagementService
{
    private readonly ILogger<LoadPointManagementService> _logger;
    private readonly ISettings _settings;
    private readonly IAppStateNotifier _appStateNotifier;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly IChangeTrackingService _changeTrackingService;
    private readonly IEntityKeyGenerationHelper _entityKeyGenerationHelper;
    private readonly IFleetTelemetryWebSocketService _fleetTelemetryWebSocketService;
    private readonly ITeslaSolarChargerContext _context;
    private readonly IConfigurationWrapper _configurationWrapper;
    private readonly IErrorHandlingService _errorHandlingService;
    private readonly IIssueKeys _issueKeys;
    private readonly IManualCarHandlingService _manualCarHandlingService;
    private readonly IBleSleepWindowService _bleSleepWindowService;

    public LoadPointManagementService(
    ILogger<LoadPointManagementService> logger,
    IConfigurationWrapper configurationWrapper,
    IErrorHandlingService errorHandlingService,
    IIssueKeys issueKeys,
    ITeslaSolarChargerContext context,
    ISettings settings,
    IAppStateNotifier appStateNotifier,
    IDateTimeProvider dateTimeProvider,
    IChangeTrackingService changeTrackingService,
    IEntityKeyGenerationHelper entityKeyGenerationHelper,
    IFleetTelemetryWebSocketService fleetTelemetryWebSocketService,
    IManualCarHandlingService manualCarHandlingService,
    IBleSleepWindowService bleSleepWindowService)
    {
        _logger = logger;
        _configurationWrapper = configurationWrapper;
        _errorHandlingService = errorHandlingService;
        _issueKeys = issueKeys;
        _context = context;
        _settings = settings;
        _appStateNotifier = appStateNotifier;
        _dateTimeProvider = dateTimeProvider;
        _changeTrackingService = changeTrackingService;
        _entityKeyGenerationHelper = entityKeyGenerationHelper;
        _fleetTelemetryWebSocketService = fleetTelemetryWebSocketService;
        _manualCarHandlingService = manualCarHandlingService;
        _bleSleepWindowService = bleSleepWindowService;
    }

    public async Task OcppStateChanged(int chargingConnectorId)
    {
        _logger.LogTrace("{method}({chargingConnectorId})", nameof(OcppStateChanged), chargingConnectorId);
        var loadpoint = _settings.LatestLoadPointCombinations
            .FirstOrDefault(l => l.ChargingConnectorId == chargingConnectorId);
        if (loadpoint == default)
        {
            _logger.LogWarning("No loadpoint with charging connector {chargingConnector} found, do not send updates to client", chargingConnectorId);
            return;
        }
        var connectorState = GetChargingConnectorOverviewState(chargingConnectorId);
        await NotifyClientsForChangedChargingConnectorValues(chargingConnectorId, connectorState).ConfigureAwait(false);
        await NotifyClientsForChangedLoadpointValues(loadpoint).ConfigureAwait(false);
    }

    public async Task CarStateChanged(int carId)
    {
        _logger.LogTrace("{method}({carId})", nameof(CarStateChanged), carId);
        var loadpoint = _settings.LatestLoadPointCombinations
            .FirstOrDefault(l => l.CarId == carId);
        if (loadpoint != default)
        {
            await NotifyClientsForChangedLoadpointValues(loadpoint);
        }
        var carState = GetCarOverviewState(carId);
        await NotifyClientsForChangedCarValues(carId, carState).ConfigureAwait(false);

    }

    public DtoCarOverviewState GetCarOverviewState(int carId)
    {
        var car = _settings.Cars.First(c => c.Id == carId);
        var carState = new DtoCarOverviewState()
        {
            CarSideSocLimit = car.SocLimit.Value,
            IsCharging = car.IsCharging.Value == true,
            IsHome = car.IsHomeGeofence.Value == true,
            IsPluggedIn = car.PluggedIn.Value == true,
            Soc = car.SoC.Value,
            IsOnline = car.IsOnline.Value,
        };
        var windowMinutes = _configurationWrapper.BleSleepWindowMinutes();
        if (windowMinutes > 0)
        {
            var sleepStatus = _bleSleepWindowService.GetStatus(carId, _dateTimeProvider.UtcNow(),
                windowMinutes, _configurationWrapper.BleSleepStabilityMinutes());
            if (sleepStatus != default)
            {
                carState.BleSleepPhase = sleepStatus.Phase;
                carState.BleSleepCountdownSeconds = sleepStatus.SecondsRemaining;
                carState.BleSleepCarClosedAndEmpty = sleepStatus.CarClosedAndEmpty;
            }
        }
        return carState;
    }

    public DtoChargingConnectorOverviewState GetChargingConnectorOverviewState(int chargingConnectorId)
    {
        _logger.LogTrace("{method}({chargingConnectorId})", nameof(GetChargingConnectorOverviewState), chargingConnectorId);
        if (!_settings.OcppConnectorStates.TryGetValue(chargingConnectorId, out var connector))
        {
            return new DtoChargingConnectorOverviewState()
            {
                IsOcppConnected = false,
            };
        }

        return new DtoChargingConnectorOverviewState()
        {
            IsCharging = connector.IsCharging.Value,
            IsPluggedIn = connector.IsPluggedIn.Value,
            IsOcppConnected = true,
        };
    }

    public async Task<HashSet<DtoLoadpointCombination>> GetCombinationsToManage()
    {
        _logger.LogTrace("{method}()", nameof(GetCombinationsToManage));
        var carIdsToManage = await _context.Cars
            .Where(c => c.ShouldBeManaged == true)
            .Select(c => c.Id)
            .ToHashSetAsync().ConfigureAwait(false);
        var connectorIdsToManage = await _context.OcppChargingStationConnectors
            .Where(c => c.ShouldBeManaged)
            .Select(c => c.Id)
            .ToHashSetAsync().ConfigureAwait(false);
        var combinations = await GetCarConnectorMatches(carIdsToManage, connectorIdsToManage, true);
        return combinations;
    }

    private async Task NotifyClientsForChangedChargingConnectorValues(int chargingConnectorId, DtoChargingConnectorOverviewState connectorState)
    {
        _logger.LogTrace("{method}({chargingConnectorId}, {@carState})", nameof(NotifyClientsForChangedChargingConnectorValues), chargingConnectorId, connectorState);
        var changes = _changeTrackingService.DetectChanges(
            DataTypeConstants.ChargingConnectorOverviewState,
            chargingConnectorId.ToString(),
            connectorState);
        if (changes != default)
        {
            await _appStateNotifier.NotifyStateUpdateAsync(changes).ConfigureAwait(false);
        }
    }

    private async Task NotifyClientsForChangedCarValues(int carId, DtoCarOverviewState carState)
    {
        _logger.LogTrace("{method}({@carState})", nameof(NotifyClientsForChangedCarValues), carState);
        var changes = _changeTrackingService.DetectChanges(
            DataTypeConstants.CarOverviewState,
            carId.ToString(),
            carState);
        if (changes != default)
        {
            await _appStateNotifier.NotifyStateUpdateAsync(changes).ConfigureAwait(false);
        }
    }

    private async Task NotifyClientsForChangedLoadpointValues(DtoLoadpointCombination loadpoint)
    {
        _logger.LogTrace("{method}({@loadpoint})", nameof(NotifyClientsForChangedLoadpointValues), loadpoint);
        var loadpointWithChargingValues = GetLoadPointWithChargingValues(loadpoint);
        var changes = _changeTrackingService.DetectChanges(
            DataTypeConstants.LoadPointOverviewValues,
            _entityKeyGenerationHelper.GetLoadPointEntityKey(loadpoint.CarId, loadpoint.ChargingConnectorId),
            loadpointWithChargingValues);
        if (changes != default)
        {
            await _appStateNotifier.NotifyStateUpdateAsync(changes).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Get all load points with their charging power and voltage details. Lightweight method without database calls.
    /// </summary>
    /// <returns></returns>
    public async Task<List<DtoLoadPointWithCurrentChargingValues>> GetLoadPointsWithChargingDetails()
    {
        _logger.LogTrace("{method}()", nameof(GetLoadPointsWithChargingDetails));
        //While vehicle data comes from Tesla (Fleet API, Fleet Telemetry, BLE) nothing updates the values of an unmanaged car,
        //so its last charging power would be counted forever, also after a restart as it is restored from the car value logs.
        //TeslaMate keeps updating unmanaged cars, so they still count there.
        var cars = _configurationWrapper.GetVehicleDataFromTesla() ? _settings.CarsToManage : _settings.Cars;
        var carIds = cars
            .Where(c => c.ChargingPowerAtHome > 0)
            .Select(c => c.Id)
            .ToHashSet();
        var connectorIds = _settings.OcppConnectorStates
            .Where(c => c.Value.ChargingPower.Value > 0)
            .Select(c => c.Key)
            .ToList();

        var matches = await GetCarConnectorMatches(carIds, connectorIds, false).ConfigureAwait(false);
        var result = new List<DtoLoadPointWithCurrentChargingValues>();
        foreach (var match in matches)
        {
            var loadPoint = GetLoadPointWithChargingValues(match);
            result.Add(loadPoint);
        }
        return result;
    }

    /// <summary>
    /// Whether a connector value was ever actually set, as opposed to still carrying the default it was constructed
    /// with. The construction timestamp is the minimum, and nothing a charge point reports can be that old.
    /// </summary>
    private static bool WasMeasured<T>(DtoTimeStampedValue<T> value) => value.Timestamp > DateTimeOffset.MinValue;

    public DtoLoadPointWithCurrentChargingValues GetLoadPointWithChargingValues(DtoLoadpointCombination match)
    {
        var loadPoint = new DtoLoadPointWithCurrentChargingValues
        {
            CarId = match.CarId,
            ChargingConnectorId = match.ChargingConnectorId,
        };
        if (match.CarId != default)
        {
            var car = _settings.Cars.First(c => c.Id == match.CarId.Value);
            loadPoint.ChargingPower = car.ChargingPowerAtHome ?? 0;
            loadPoint.ChargingVoltage = car.ChargerVoltage.Value ?? _settings.AverageHomeGridVoltage ?? 230;
            //As Tesla has a bug for low currents, we use the requested current if it is lower than the actual current.
            var actualCurrent = car.ChargerActualCurrent.Value > car.ChargerRequestedCurrent.Value ? car.ChargerRequestedCurrent.Value.Value : (car.ChargerActualCurrent.Value ?? 0);
            loadPoint.ChargingCurrent = car.IsHomeGeofence.Value == true ? actualCurrent : 0;
            loadPoint.ChargingPhases = car.ActualPhases;
            loadPoint.IsChargingAtHome = (car.IsCharging.Value == true) && (car.IsHomeGeofence.Value == true);
        }
        if (match.ChargingConnectorId != default)
        {
            if (_settings.OcppConnectorStates.TryGetValue(match.ChargingConnectorId.Value, out var connector))
            {
                //A reconnect installs a fresh connector state, and its defaults are zeroes that were never measured.
                //Publishing those as the current values made every OCPP reconnect show 0 W at 0 A on the way back,
                //until the first meter value arrived seconds later. A value that was never set carries nothing, so
                //whatever the car reported stays.
                if (WasMeasured(connector.ChargingPower))
                {
                    loadPoint.ChargingPower = connector.ChargingPower.Value;
                }
                if (WasMeasured(connector.ChargingVoltage))
                {
                    loadPoint.ChargingVoltage = (int)connector.ChargingVoltage.Value;
                }
                if (WasMeasured(connector.ChargingCurrent))
                {
                    loadPoint.ChargingCurrent = connector.ChargingCurrent.Value;
                }
                if (WasMeasured(connector.PhaseCount))
                {
                    loadPoint.ChargingPhases = connector.PhaseCount.Value;
                }
                if (WasMeasured(connector.IsCharging))
                {
                    loadPoint.IsChargingAtHome = connector.IsCharging.Value;
                }
            }
        }

        return loadPoint;
    }

    /// <summary>
    /// Retrieves a list of load points that are eligible for management, including associated car and charging
    /// connector information as applicable.
    /// </summary>
    /// <remarks>Each load point in the returned list may include data from both a car and a charging
    /// connector, depending on availability. Non-Tesla cars without a charging connector are included at the end of the
    /// list. The ordering prioritizes load points with connectors and higher charging priority.</remarks>
    /// <returns>A list of <see cref="DtoLoadPointOverview"/> objects representing load points available for management. The list
    /// may be empty if no load points meet the criteria.</returns>
    public async Task<List<DtoLoadPointOverview>> GetLoadPointsToManage()
    {
        _logger.LogTrace("{method}()", nameof(GetLoadPointsToManage));
        var carData = await _context.Cars
            .Where(c => c.ShouldBeManaged == true)
            .Select(c => new
            {
                c.Id,
                MinCurrent = c.MinimumAmpere,
                MaxCurrent = c.MaximumAmpere,
                c.CarType,
            })
            .ToHashSetAsync();
        var connectorData = await _context.OcppChargingStationConnectors
            .Where(c => c.ShouldBeManaged)
            .Select(c => new
            {
                c.Id,
                c.MinCurrent,
                c.MaxCurrent,
                MaxPhases = c.ConnectedPhasesCount,
                c.ChargingPriority,
            })
            .ToHashSetAsync();
        var connectorPairs = await GetCarConnectorMatches(carData.Select(c => c.Id), connectorData.Select(c => c.Id), true).ConfigureAwait(false);
        var result = new List<DtoLoadPointOverview>();
        foreach (var pair in connectorPairs)
        {
            var loadPoint = new DtoLoadPointOverview()
            {
                CarId = pair.CarId,
                ChargingConnectorId = pair.ChargingConnectorId,
            };
            if (pair.CarId != default)
            {
                var databaseCar = carData.First(c => c.Id == pair.CarId);
                loadPoint.MaxCurrent = databaseCar.MaxCurrent;
                loadPoint.MinCurrent = databaseCar.MinCurrent;

                var dtoCar = _settings.Cars.First(c => c.Id == pair.CarId.Value);
                var actualCurrent = dtoCar.ChargerActualCurrent.Value > dtoCar.ChargerRequestedCurrent.Value ? dtoCar.ChargerRequestedCurrent.Value.Value : dtoCar.ChargerActualCurrent.Value;
                loadPoint.ActualCurrent = actualCurrent;
                loadPoint.ActualPhases = dtoCar.ActualPhases;
                loadPoint.MaxPhases = dtoCar.ActualPhases;
                loadPoint.ChargingPower = dtoCar.ChargingPowerAtHome;
                loadPoint.ChargingPriority = dtoCar.ChargingPriority;
                loadPoint.IsHome = dtoCar.IsHomeGeofence.Value;
                loadPoint.IsPluggedIn = dtoCar.PluggedIn.Value == true;
                loadPoint.EstimatedVoltageWhileCharging = CalculateEstimatedChargerVoltageWhileCharging(dtoCar.ChargerVoltage.Value);
                loadPoint.ManageChargingPowerByCar = databaseCar.CarType == CarType.Tesla;
                loadPoint.CarType = databaseCar.CarType;
            }

            if (pair.ChargingConnectorId != default)
            {
                var databaseConnector = connectorData.First(c => c.Id == pair.ChargingConnectorId);
                if ((loadPoint.MaxCurrent == null) || (loadPoint.MaxCurrent > databaseConnector.MaxCurrent))
                {
                    loadPoint.MaxCurrent = databaseConnector.MaxCurrent;
                }
                if ((loadPoint.MinCurrent == null) || (loadPoint.MinCurrent < databaseConnector.MinCurrent))
                {
                    loadPoint.MinCurrent = databaseConnector.MinCurrent;
                }
                if ((loadPoint.MaxPhases == null) || (loadPoint.MaxPhases < databaseConnector.MaxPhases))
                {
                    loadPoint.MaxPhases = databaseConnector.MaxPhases;
                }
                if ((loadPoint.ChargingPriority == null) || (loadPoint.ChargingPriority > databaseConnector.ChargingPriority))
                {
                    loadPoint.ChargingPriority = databaseConnector.ChargingPriority;
                }

                var connectorState = _settings.OcppConnectorStates.GetValueOrDefault(pair.ChargingConnectorId.Value);
                if (connectorState != default)
                {
                    loadPoint.ActualCurrent = connectorState.ChargingCurrent.Value;
                    loadPoint.ActualPhases = connectorState.PhaseCount.Value;
                    loadPoint.ChargingPower = connectorState.ChargingPower.Value;
                    loadPoint.IsPluggedIn = connectorState.IsPluggedIn.Value;
                    loadPoint.EstimatedVoltageWhileCharging = CalculateEstimatedChargerVoltageWhileCharging((int?)connectorState.ChargingVoltage.Value);
                    //Charging connectors are always home connectors
                    loadPoint.IsHome = true;
                }
            }
            result.Add(loadPoint);
        }
        //Display cars that are no Teslas (so can not be managed by themselves) without a charging connector at the end
        return result
            .OrderBy(lp => lp.ChargingConnectorId == null && lp.CarType != CarType.Tesla ? 1 : 0)
            .ThenBy(lp => lp.ChargingPriority ?? 99)
            .ToList();
    }

    public async Task<HashSet<DtoLoadpointCombination>> GetCarConnectorMatches(IEnumerable<int> carIds, IEnumerable<int> connectorIds, bool updateSettingsMatches)
    {
        _logger.LogTrace("{methdod}({@carId}, {@connectorIds}, {updateSettingsMatches})", nameof(GetCarConnectorMatches), carIds, connectorIds, updateSettingsMatches);
        var matches = new HashSet<DtoLoadpointCombination>();
        var errorForMultipleMatches = false;
        var maxTimeDiff = _configurationWrapper.MaxPluggedInTimeDifferenceToMatchCarAndOcppConnector();

        var plugInRelevantCarData = _settings.Cars.Where(c => carIds.Contains(c.Id)).Select(
            c => new
            {
                c.Id,
                c.PluggedIn,
                c.IsHomeGeofence,
            }).ToList();
        _logger.LogTrace("Logging states of carIds.");
        foreach (var plugInRelevantCarDatum in plugInRelevantCarData)
        {
            _logger.LogTrace("{@carDatum}", plugInRelevantCarDatum);
        }

        foreach (var connectorId in connectorIds)
        {
            _logger.LogTrace("Processing connector {connectorId}", connectorId);
            if (!_settings.OcppConnectorStates.TryGetValue(connectorId, out var connectorState))
            {
                _logger.LogDebug("No OCPP connector state found for connector {connectorId}", connectorId);
                matches.Add(new(null, connectorId));
                continue;
            }

            if (connectorState.IsPluggedIn.Value != true)
            {
                _logger.LogDebug("Connector {connectorId} is not plugged in, therefore no car can be set as car for charging connector.", connectorId);
                matches.Add(new(null, connectorId));
                continue;
            }

            if (_settings.ConfirmedLoadPointCarCombinations.TryGetValue(connectorId, out var value))
            {
                _logger.LogDebug("Found match in {settings}.{manualSetCombinations} for connector {connectorId}", nameof(_settings), nameof(_settings.ConfirmedLoadPointCarCombinations), connectorId);
                var matchValid = true;
                var carId = value.carId;
                if (carId != default)
                {
                    _logger.LogTrace("Found car {carId} for connector {connectorId} in manual set combinations", carId, connectorId);
                    var car = _settings.Cars.First(c => c.Id == carId.Value);
                    if (car.ShouldBeManaged != true)
                    {
                        _logger.LogDebug("Car {carId} is not managed anymore, therefore it can not be set as car for charging connector {connectorId}.", carId, connectorId);
                        matchValid = false;
                    }

                    if (car.PluggedIn.Value != true)
                    {
                        _logger.LogDebug("Car {carId} is not plugged in, therefore it can not be set as car for charging connector {connectorId}.", carId, connectorId);
                        matchValid = false;
                    }

                    if (car.PluggedIn.LastChanged > value.combinationTimeStamp)
                    {
                        _logger.LogDebug("Car {carId} changed plugged in state since setup of manual car combination", carId);
                        matchValid = false;
                    }
                }
                _logger.LogTrace("Match valid: {matchValid}; combinationTimeStamp: {combinationTimeStamp}; lastPluggedInChange: {lastPluggedInChange}; plugged in state: {pluggedIn}",
                    matchValid, value.combinationTimeStamp, connectorState.IsPluggedIn.LastChanged, connectorState.IsPluggedIn.Value);
                if (matchValid
                        && (value.combinationTimeStamp >= connectorState.IsPluggedIn.LastChanged)
                        && connectorState.IsPluggedIn.Value)
                {
                    _logger.LogDebug("Car {carId} is valid for connector {connectorId} in manual set combinations", value.carId, connectorId);
                    matches.Add(new(value.carId, connectorId));
                    continue;
                }
            }


            if (connectorState.IsPluggedIn.LastChanged == default)
            {
                matches.Add(new(null, connectorId));
                continue;
            }

            var matchWindowStart = connectorState.IsPluggedIn.LastChanged.Value.Add(-maxTimeDiff);
            var matchWindowEnd = connectorState.IsPluggedIn.LastChanged.Value.Add(maxTimeDiff);
            _logger.LogTrace("Charging Connector {chargingConnectorId} match window start {matchWindowStart}, {matchWindowEnd}",
                connectorId, matchWindowStart, matchWindowEnd);

            var chargerDatabaseInformation = await _context.OcppChargingStationConnectors
                .Where(c => c.Id == connectorId)
                .Select(c => new
                {
                    AllowedCars = c.AllowedCars
                        .Select(ac => new
                        {
                            ac.CarId,
                            ac.Car.CarType,
                            ac.Car.UseFleetTelemetry,
                            ac.Car.UseBle,
                            ac.Car.ShouldBeManaged,
                        }).ToHashSet(),
                    c.AllowGuestCars,
                })
                .FirstAsync().ConfigureAwait(false);


            //Cars whose pilot current can be observed are only matched by a pilot current probe: a plug in time also
            //matches a car plugged into another wallbox at the same time.
            var matchingCars = plugInRelevantCarData
                .Where(car => car.PluggedIn.LastChanged >= matchWindowStart
                              && car.PluggedIn.LastChanged <= matchWindowEnd
                              && car.IsHomeGeofence.Value == true
                              && car.PluggedIn.Value == true
                              && chargerDatabaseInformation.AllowedCars.Any(ac => ac.CarId == car.Id
                                  && !PilotCurrentProbeService.CanObservePilotCurrent(ac.CarType, ac.UseFleetTelemetry, ac.UseBle, _configurationWrapper)))
                .ToList();

            if (matchingCars.Count == 1)
            {
                var carId = matchingCars.First().Id;
                _logger.LogTrace("Found car match for {connectorId}: {carId}", connectorId, carId);
                matches.Add(new(carId, connectorId));
            }
            else if (matchingCars.Count > 1)
            {
                _logger.LogTrace("Found car match for {connectorId}: {@cars}", connectorId, matchingCars);
                errorForMultipleMatches = true;
            }
            else
            {
                _logger.LogTrace("Found no car match for {connectorId}. Checking for manual cars.", connectorId);
                if (chargerDatabaseInformation.AllowGuestCars)
                {
                    _logger.LogTrace("Guest cars are allowed for charging connector {connectorId}, therefore no manual car can be estimated as connected", connectorId);
                    matches.Add(new(null, connectorId));
                }
                else
                {
                    var manualCars = chargerDatabaseInformation.AllowedCars
                        .Where(c => c.CarType != CarType.Tesla)
                        .ToList();
                    if (manualCars.Count == 1 && manualCars.First().ShouldBeManaged == true)
                    {
                        _logger.LogTrace("Only one manual car ({carId}) for connector {connectorId} found, use it", manualCars.First().CarId, connectorId);
                        matches.Add(new(manualCars.First().CarId, connectorId));
                    }
                    else
                    {
                        _logger.LogTrace("No car match for connector {connectorId} found, and no single manual car could be determined", connectorId);
                        matches.Add(new(null, connectorId));
                    }
                }
            }
        }

        foreach (var carId in carIds)
        {
            if (!matches.Any(c => c.CarId == carId))
            {
                _logger.LogTrace("Add additional loadpoint for car {carId} as did not match to any charging connector", carId);
                matches.Add(new(carId, null));
            }
        }

        if (errorForMultipleMatches)
        {
            var waitSeconds = _configurationWrapper.MaxPluggedInTimeDifferenceToMatchCarAndOcppConnector().TotalSeconds * 3;
            await _errorHandlingService.HandleError(
                nameof(LoadPointManagementService),
                nameof(GetCarConnectorMatches),
                "Could not autodetect cars plugged in charging points",
                $"Multiple cars matched to a single charging connector. Unplug all but one car and wait {waitSeconds} seconds between each plugin.",
                _issueKeys.MultipleCarsMatchChargingConnector,
                null,
                null).ConfigureAwait(false);
        }
        else
        {
            await _errorHandlingService.HandleErrorResolved(_issueKeys.MultipleCarsMatchChargingConnector, null).ConfigureAwait(false);
        }

        if (updateSettingsMatches && (!_settings.LatestLoadPointCombinations.SetEquals(matches)))
        {
            var lostCarIds = _settings.LatestLoadPointCombinations
                .Except(matches)
                .Where(l => l.CarId != default)
                .Select(l => l.CarId!.Value)
                .ToHashSet();
            var gainedCarIds = matches
                .Except(_settings.LatestLoadPointCombinations)
                .Where(l => l.CarId != default && l.ChargingConnectorId != default)
                .Select(x => new
                {
                    CarId = x.CarId!.Value,
                    ChargingConnectorId = x.ChargingConnectorId!.Value,
                })
                .ToHashSet();

            foreach (var lostCarId in lostCarIds)
            {
                var isNotTesla = await _context.Cars.Where(c => c.Id == lostCarId && c.CarType != CarType.Tesla).AnyAsync();
                if (isNotTesla)
                {
                    var result = await _manualCarHandlingService.HandleConnectorUnassignmentAsync(lostCarId, _dateTimeProvider.DateTimeOffSetUtcNow());
                    if (result.StateChanged)
                    {
                        await CarStateChanged(lostCarId);
                    }
                }
            }

            foreach (var gainedCarId in gainedCarIds)
            {
                var isNotTesla = await _context.Cars.Where(c => c.Id == gainedCarId.CarId && c.CarType != CarType.Tesla).AnyAsync();
                if (isNotTesla)
                {
                    var couldGetState = _settings.OcppConnectorStates.TryGetValue(gainedCarId.ChargingConnectorId, out var connectorState);
                    var result = await _manualCarHandlingService.HandleConnectorAssignmentAsync(gainedCarId.CarId, couldGetState && connectorState?.IsCharging.Value == true, _dateTimeProvider.DateTimeOffSetUtcNow());
                    if (result.StateChanged)
                    {
                        await CarStateChanged(gainedCarId.CarId);
                    }
                }
            }

            _settings.LatestLoadPointCombinations = matches.ToHashSet();
            var changes = new StateUpdateDto()
            {
                DataType = DataTypeConstants.LoadPointMatchesChangeTrigger,
                Timestamp = _dateTimeProvider.DateTimeOffSetUtcNow(),
            };
            await _appStateNotifier.NotifyStateUpdateAsync(changes).ConfigureAwait(false);
        }

        foreach (var match in matches)
        {
            if (match.CarId != default && match.ChargingConnectorId != default)
            {
                var car = _settings.Cars.FirstOrDefault(c => c.Id == match.CarId);
                if (car != default)
                {
                    car.LastMatchedToChargingConnector = _dateTimeProvider.DateTimeOffSetUtcNow();
                }
            }
        }
        return matches;
    }

    public async Task UpdateChargingConnectorCar(int chargingConnectorId, int? carId)
    {
        _logger.LogTrace("{method}({chargingConnectorId}, {carId})", nameof(UpdateChargingConnectorCar), chargingConnectorId, carId);
        var currentDate = _dateTimeProvider.DateTimeOffSetUtcNow();
        if (_settings.OcppConnectorStates.TryGetValue(chargingConnectorId, out var state))
        {
            if (!state.IsPluggedIn.Value)
            {
                throw new InvalidOperationException("Connector is not plugged in, therefore no car can be set");
            }
        }
        else
        {
            throw new InvalidOperationException("Charging connector is not connected via OCPP");
        }
        var loadPointBeforeChange = _settings.LatestLoadPointCombinations
            .FirstOrDefault(l => l.ChargingConnectorId == chargingConnectorId);
        var carIdBeforeChange = loadPointBeforeChange?.CarId;
        if (carIdBeforeChange != default)
        {
            await _manualCarHandlingService
                .HandleConnectorUnassignmentAsync(carIdBeforeChange.Value, currentDate)
                .ConfigureAwait(false);
        }
        if (carId != default)
        {
            var manualResult = await _manualCarHandlingService
                .HandleConnectorAssignmentAsync(carId.Value, state.IsCharging.Value, currentDate)
                .ConfigureAwait(false);
            if (!manualResult.IsManualCar)
            {
                var car = _settings.Cars.First(c => c.Id == carId.Value);
                if (car.PluggedIn.Value != true)
                {
                    throw new InvalidOperationException("Car is not plugged in, therefore it can not be set as car for charging connector.");
                }
            }

        }
        _settings.ConfirmedLoadPointCarCombinations[chargingConnectorId] = (carId, currentDate);
        await GetLoadPointsToManage().ConfigureAwait(false);
        if (carIdBeforeChange != default)
        {
            await CarStateChanged(carIdBeforeChange.Value);
        }
        if (carId != default)
        {
            await CarStateChanged(carId.Value);
        }

    }

    private int CalculateEstimatedChargerVoltageWhileCharging(int? actualVoltage)
    {
        _logger.LogTrace("{method}({actualVoltage})", nameof(CalculateEstimatedChargerVoltageWhileCharging), actualVoltage);
        if (actualVoltage == default || actualVoltage <= 70)
        {
            return _settings.AverageHomeGridVoltage ?? 230;
        }
        return actualVoltage.Value;
    }
}
