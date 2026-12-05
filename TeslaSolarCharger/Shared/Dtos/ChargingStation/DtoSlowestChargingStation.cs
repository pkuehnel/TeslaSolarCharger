namespace TeslaSolarCharger.Shared.Dtos.ChargingStation;

/// <summary>
/// The managed charging station with the longest MeterValueSampleInterval (the default of five seconds while none was
/// stored yet). It determines the minimum time between power changes.
/// </summary>
public record DtoSlowestChargingStation(string ChargepointId, int MeterValueSampleIntervalSeconds);
