using System.Collections.Concurrent;
using TeslaSolarCharger.Shared.Dtos.Home;
using TeslaSolarCharger.Shared.Dtos.HomeBatteryControl;
using TeslaSolarCharger.Shared.Dtos.Settings;

namespace TeslaSolarCharger.Shared.Dtos.Contracts;

public interface ISettings
{
    int? InverterPower { get; set; }
    int? Overage { get; set; }
    int? HomeBatterySoc { get; set; }
    int? HomeBatteryPower { get; set; }
    bool ControlledACarAtLastCycle { get; set; }
    DateTimeOffset LastPvValueUpdate { get; set; }
    int? AverageHomeGridVoltage { get; set; }
    bool CrashedOnStartup { get; set; }
    string? StartupCrashMessage { get; set; }
    List<DtoCar> Cars { get; set; }
    List<DtoCar> CarsToManage { get; }
    bool RestartNeeded { get; set; }
    ConcurrentDictionary<int, string> RawRestRequestResults { get; set; }
    ConcurrentDictionary<int, string> RawRestValues { get; set; }
    Dictionary<int, decimal?> CalculatedRestValues { get; set; }
    bool IsStartupCompleted { get; set; }
    DtoProgress? ChargePricesUpdateProgress { get; set; }
    //Keyed by the id of the car currently being deleted, so concurrent deletions (e.g. multiple browser tabs)
    //do not clobber each other's progress. An entry exists only while that car's deletion is running.
    ConcurrentDictionary<int, DtoCarDeletionProgress> CarDeletionProgresses { get; set; }
    //Keyed by the id of the charging station currently being deleted, so concurrent deletions do not clobber
    //each other's progress. An entry exists only while that station's deletion is running.
    ConcurrentDictionary<int, DtoChargingStationDeletionProgress> ChargingStationDeletionProgresses { get; set; }
    DateTimeOffset? StartupTime { get; set; }
    int LastPvDemoCase { get; set; }
    bool IsPreRelease { get; set; }

    /// <summary>
    /// Key is Id of the connector in database
    /// </summary>
    ConcurrentDictionary<int, DtoOcppConnectorState> OcppConnectorStates { get; set; }

    /// <summary>
    /// Why the configuration of a charging station failed on its last connect, keyed by its ChargepointId. Such a
    /// charging station is disconnected and not controlled until it accepts the configuration on a later connect.
    /// </summary>
    ConcurrentDictionary<string, string> OcppChargePointConfigurationErrors { get; set; }

    ConcurrentBag<DtoChargingSchedule> ChargingSchedules { get; set; }
    ConcurrentBag<NotChargingWithExpectedPowerReasonTemplate> GenericNotChargingWithExpectedPowerReasons { get; set; }
    ConcurrentDictionary<(int? carId, int? connectorId), List<NotChargingWithExpectedPowerReasonTemplate>> LoadPointSpecificNotChargingWithExpectedPowerReasons { get; set; }
    /// <summary>
    /// Car per charging connector that was either chosen by the user or identified by a pilot current probe. Valid as
    /// long as neither the car nor the connector was unplugged since.
    /// </summary>
    ConcurrentDictionary<int, (int? carId, DateTimeOffset combinationTimeStamp)> ConfirmedLoadPointCarCombinations { get; set; }
    /// <summary>
    /// When each charging connector was last probed for the car plugged into it.
    /// </summary>
    ConcurrentDictionary<int, DateTimeOffset> LastPilotCurrentProbes { get; set; }
    HashSet<DtoLoadpointCombination> LatestLoadPointCombinations { get; set; }
    int? LastLoggedHomeBatterySoc { get; set; }
    int? LearnedHomeBatteryChargingEnergyWh { get; set; }
    int? LearnedHomeBatteryDischargingEnergyWh { get; set; }
    ConcurrentDictionary<int, int> LearnedCarUsableEnergiesWh { get; set; }
    ConcurrentDictionary<int, DateTimeOffset> CarsWithNonZeroMeterValueAddedLastCycle { get; set; }
    ConcurrentDictionary<int, DateTimeOffset> ChargingConnectorsWithNonZeroMeterValueAddedLastCycle { get; set; }
    NextSunEvent NextSunEvent { get; set; }
    bool IsHomeBatteryDischargingActive { get; set; }
    ConcurrentBag<DtoHomeBatteryScheduleWindow> HomeBatteryScheduleWindows { get; set; }
}
