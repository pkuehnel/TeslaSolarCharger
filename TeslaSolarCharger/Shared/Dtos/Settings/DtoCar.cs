using TeslaSolarCharger.Shared.Enums;

namespace TeslaSolarCharger.Shared.Dtos.Settings;

public class DtoCar
{
    public int Id { get; set; }
    public string Vin { get; set; } = null!;
    public int? TeslaMateCarId { get; set; }

    public ChargeModeV2 ChargeModeV2 { get; set; }

    public int MinimumSoC { get; set; }

    public int MaximumAmpere { get; set; }

    public int MinimumAmpere { get; set; }

    public int UsableEnergy { get; set; }

    public bool? ShouldBeManaged { get; set; } = true;

    public int ChargingPriority { get; set; }

    public string? Name { get; set; }
    public DtoTimeStampedValue<bool?> ShouldStartCharging { get; set; } = new(DateTimeOffset.MinValue, null);
    public DtoTimeStampedValue<bool?> ShouldStopCharging { get; set; } = new(DateTimeOffset.MinValue, null);
    public DtoTimeStampedValue<int?> SoC { get; set; } = new(DateTimeOffset.MinValue, null);
    public DtoTimeStampedValue<int?> SocLimit { get; set; } = new(DateTimeOffset.MinValue, null);
    public DtoTimeStampedValue<bool?> IsHomeGeofence { get; set; } = new(DateTimeOffset.MinValue, null);
    public DtoTimeStampedValue<int> LastSetAmp { get; set; } = new DtoTimeStampedValue<int>(DateTimeOffset.MinValue, 0);
    public DtoTimeStampedValue<int?> ChargerPhases { get; set; } = new(DateTimeOffset.MinValue, null);

    public int ActualPhases => ChargerPhases.Value is null or > 1 ? 3 : 1;

    public DtoTimeStampedValue<int?> ChargerVoltage { get; set; } = new(DateTimeOffset.MinValue, null);
    public DtoTimeStampedValue<int?> ChargerActualCurrent { get; set; } = new(DateTimeOffset.MinValue, null);

    public DtoTimeStampedValue<int?> ChargerPilotCurrent { get; set; } = new(DateTimeOffset.MinValue, null);
    public DtoTimeStampedValue<int?> ChargerRequestedCurrent { get; set; } = new(DateTimeOffset.MinValue, null);
    public DtoTimeStampedValue<double?> MinBatteryTemperature { get; set; } = new(DateTimeOffset.MinValue, null);
    public DtoTimeStampedValue<double?> MaxBatteryTemperature { get; set; } = new(DateTimeOffset.MinValue, null);

    public DtoTimeStampedValue<bool?> PluggedIn { get; set; } = new(DateTimeOffset.MinValue, null);
    public DtoTimeStampedValue<bool?> IsCharging { get; set; } = new(DateTimeOffset.MinValue, null);
    public DtoTimeStampedValue<bool?> IsOnline { get; set; } = new(DateTimeOffset.MinValue, null);

    public DtoTimeStampedValue<double?> Latitude { get; set; } = new(DateTimeOffset.MinValue, null);
    public DtoTimeStampedValue<double?> Longitude { get; set; } = new(DateTimeOffset.MinValue, null);
    public DtoTimeStampedValue<int?> DistanceToHomeGeofence { get; set; } = new(DateTimeOffset.MinValue, null);

    public DateTimeOffset? LastMatchedToChargingConnector { get; set; }

    /// <summary>
    /// When the car last refused a charge start because the charger does not supply power.
    /// </summary>
    public DateTimeOffset? ChargeStartRefusedForMissingPower { get; set; }

    /// <summary>
    /// The car wants to charge but waits for the charger to supply power, so sending another charge start is useless.
    /// Ends as soon as the charger offers a different current, the car is unplugged or the car starts charging. A
    /// charging state that changed after the refusal ends it for good, so a charge that stops again does not bring the
    /// old refusal back.
    /// </summary>
    public bool IsWaitingForChargerPower => ChargeStartRefusedForMissingPower is { } refusedAt
                                            && IsCharging.Value != true
                                            && !(IsCharging.LastChanged > refusedAt)
                                            && !(PluggedIn.LastChanged > refusedAt)
                                            && !(ChargerPilotCurrent.LastChanged > refusedAt);

    /// <summary>
    /// Calculated from the last known car values, which are not updated anymore for an unmanaged car whose data comes
    /// from Tesla. ILoadPointManagementService.GetLoadPointsWithChargingDetails only counts it for cars whose values are
    /// still updated.
    /// </summary>
    public int? ChargingPowerAtHome
    {
        get
        {
            if (IsHomeGeofence.Value == true)
            {
                return ChargingPower;
            }

            return 0;
        }
    }

    private int? ChargingPower
    {
        get
        {
            var actualCurrent = ChargerActualCurrent.Value;
            if (actualCurrent > ChargerRequestedCurrent.Value)
            {
                actualCurrent = ChargerRequestedCurrent.Value;
            }
            return actualCurrent * ChargerVoltage.Value * ActualPhases;
        }
    }

    public bool UseBle { get; set; }
    public string? BleApiBaseUrl { get; set; }

    /// <summary>
    /// Stable id (BD address) of the Bluetooth adapter this car should be reached through. Null means the BLE
    /// container's default adapter.
    /// </summary>
    public string? BleAdapterAddress { get; set; }
    public DtoTimeStampedValue<DateTime?> EarliestHomeArrival { get; set; } = new(DateTimeOffset.MinValue, null);
    public List<DateTime> WakeUpCalls { get; set; } = new List<DateTime>();
    public List<DateTime> VehicleDataCalls { get; set; } = new List<DateTime>();
    public List<DateTime> VehicleCalls { get; set; } = new List<DateTime>();
    public List<DateTime> ChargeStartCalls { get; set; } = new List<DateTime>();
    public List<DateTime> ChargeStopCalls { get; set; } = new List<DateTime>();
    public List<DateTime> SetChargingAmpsCall { get; set; } = new List<DateTime>();
    public List<DateTime> OtherCommandCalls { get; set; } = new List<DateTime>();

    /// <summary>
    /// Until when the Solar4Car backend's command budget blocks rate limited Fleet API commands, wake ups and Fleet API access
    /// tests of this car, as known from the last budget request. Only blocks are remembered, as they can only end early when
    /// a license is bought, while anything allowed can be used up by the next command.
    /// </summary>
    public DtoFleetApiBudgetBlocks FleetApiBudgetBlocks { get; set; } = new();
}
