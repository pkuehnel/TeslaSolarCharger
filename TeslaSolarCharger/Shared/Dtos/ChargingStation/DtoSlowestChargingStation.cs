namespace TeslaSolarCharger.Shared.Dtos.ChargingStation;

/// <summary>
/// The managed charging station with the longest accepted MeterValueSampleInterval above the default. It determines
/// the minimum time between power changes.
/// </summary>
public record DtoSlowestChargingStation(string ChargepointId, int MeterValueSampleIntervalSeconds);
