using TeslaSolarCharger.Shared.Dtos.ChargingStation;

namespace TeslaSolarCharger.Server.Services.Contracts;

public interface IOcppChargingStationConfigurationService
{
    Task AddChargingStationIfNotExisting(string chargepointId, CancellationToken httpContextRequestAborted);
    Task<List<DtoChargingStation>> GetChargingStations();
    Task UpdateChargingStationConnector(DtoChargingStationConnector dtoChargingStation);
    Task DeleteChargingStation(int chargingStationId);
    Task<List<DtoChargingStationConnector>> GetChargingStationConnectors(int chargingStationId);
    Task<Dictionary<int, string>> GetCarOptions();
    /// <summary>
    /// The managed charging station with the longest MeterValueSampleInterval above the default of five seconds, or
    /// null if there is none. It determines the minimum time between power changes.
    /// </summary>
    Task<DtoSlowestChargingStation?> GetSlowestChargingStation();
}
