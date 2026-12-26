namespace TeslaSolarCharger.Server.Dtos.Ocpp;

/// <summary>The MeterValueSampleInterval a charge point accepted and how it answered (Accepted or RebootRequired).</summary>
public record DtoMeterValueSampleIntervalChange(int IntervalSeconds, ConfigurationStatus Status);
