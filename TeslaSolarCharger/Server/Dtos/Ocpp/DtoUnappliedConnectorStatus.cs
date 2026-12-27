namespace TeslaSolarCharger.Server.Dtos.Ocpp;

/// <summary>A status a charge point reported for a connector, with the time it applies to.</summary>
public sealed record DtoUnappliedConnectorStatus(ChargePointStatus Status, DateTimeOffset Timestamp);
