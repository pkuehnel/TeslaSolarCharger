namespace TeslaSolarCharger.Model.Entities.TeslaSolarCharger;

public class OcppChargingStation
{
    public OcppChargingStation(string chargepointId)
    {
        ChargepointId = chargepointId;
    }

    public int Id { get; set; }
    public string ChargepointId { get; set; }
    public bool? CanSwitchBetween1And3Phases { get; set; }
    /// <summary>
    /// The MeterValueSampleInterval in seconds the charge point accepted on its last successful configuration (re-tested
    /// on every connect). Null if it has not been configured since this was introduced, treated as the default of five
    /// seconds.
    /// </summary>
    public int? MeterValueSampleIntervalSeconds { get; set; }

    public List<OcppChargingStationConnector> Connectors { get; set; } = new();
}
