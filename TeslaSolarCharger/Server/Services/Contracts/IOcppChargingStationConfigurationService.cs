using TeslaSolarCharger.Shared.Dtos.ChargingStation;

namespace TeslaSolarCharger.Server.Services.Contracts;

public interface IOcppChargingStationConfigurationService
{
    /// <summary>
    /// Configures a connecting charging station and stores it with its connectors.
    /// </summary>
    /// <returns>Null if the charging station accepted every required configuration key, otherwise why not; it must
    /// then not be used.</returns>
    Task<string?> AddChargingStationIfNotExisting(string chargepointId, CancellationToken httpContextRequestAborted);
    Task<List<DtoChargingStation>> GetChargingStations();
    Task UpdateChargingStationConnector(DtoChargingStationConnector dtoChargingStation);
    Task DeleteChargingStation(int chargingStationId);
    Task<List<DtoChargingStationConnector>> GetChargingStationConnectors(int chargingStationId);
    Task<Dictionary<int, string>> GetCarOptions();
    /// <summary>
    /// The managed charging station with the longest MeterValueSampleInterval (the default of five seconds if it was
    /// not stored yet), or null if no charging station is managed. It determines the minimum time between power changes.
    /// </summary>
    Task<DtoSlowestChargingStation?> GetSlowestChargingStation();
}
