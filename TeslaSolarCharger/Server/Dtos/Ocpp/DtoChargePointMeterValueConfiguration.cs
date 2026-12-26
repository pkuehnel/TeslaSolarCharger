namespace TeslaSolarCharger.Server.Dtos.Ocpp;

/// <summary>The outcome of configuring the meter values of a charge point that accepted every key.</summary>
/// <param name="MeterValueSampleIntervalSeconds">The MeterValueSampleInterval the charge point uses now.</param>
/// <param name="RebootRequired">Whether a changed key only takes effect after a reboot.</param>
public record DtoChargePointMeterValueConfiguration(int MeterValueSampleIntervalSeconds, bool RebootRequired);
