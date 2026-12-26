namespace TeslaSolarCharger.Shared.Dtos.BaseConfiguration;

/// <summary>
/// Central place for the current default value of configuration settings that are stored as nullable so the default
/// can be changed between releases without overwriting an explicit user choice. A nullable setting resolves to the
/// value here when the user never set it (see the corresponding <c>ConfigurationWrapper</c> getters). Changing a
/// default for a future release is a one line edit here and only affects users who never set the value themselves.
/// </summary>
public static class ConfigurationDefaults
{
    /// <summary>
    /// Seconds between two BLE data refresh runs. The refresh is decoupled from the charging cycle, so a car that is
    /// slow to answer (or absent) can no longer delay the charging value calculation.
    /// </summary>
    public const int BleDataRefreshIntervalSeconds = 13;

    /// <summary>
    /// Minutes an idle BLE car is not polled via the infotainment system so its standby timer can run out and it can
    /// fall asleep. VCSEC (body controller state) polling continues. A single infotainment poll happens when the
    /// window expires. 0 disables the whole BLE sleep window feature.
    /// </summary>
    public const int BleSleepWindowMinutes = 13;

    /// <summary>
    /// Minutes of unchanged BLE polls (doors/frunk/trunk closed and unchanged, plugged in state, charge limit and no
    /// occupant) before a BLE sleep window starts.
    /// </summary>
    public const int BleSleepStabilityMinutes = 5;

    /// <summary>
    /// How old the newest evidence about a car may be and still count as present. Both its BLE advertisements and the
    /// commands it answered count: a Tesla emits nothing at all while it holds a connection, so the two sources cover
    /// exactly the periods the other cannot. A car not heard for this long counts as away, provided the scan has been
    /// running for at least this long.
    /// </summary>
    public const int BlePresenceMaxAgeSeconds = 180;

    /// <summary>
    /// Percentage points of the home battery's usable energy added to the predicted house consumption until solar self
    /// sufficiency. HomeBatteryScheduleService charges at most this much energy from the grid for the house; negative
    /// values charge less than predicted. Grid charging for planned car charging is not limited by it.
    /// </summary>
    public const int ChargeHomeBatterySocBuffer = -25;

    /// <summary>
    /// Longest OCPP meter value interval in seconds: the upper bound when a charging station rejects shorter
    /// MeterValueSampleIntervals, and the ClockAlignedDataInterval. See <see cref="Helper.OcppMeterValueIntervalHelper"/>.
    /// </summary>
    public const int OcppMaxMeterValueIntervalSeconds = 60;

    /// <summary>
    /// Whether the file log level is kept across restarts when the user never decided. False keeps the behaviour from
    /// before the setting existed: every restart starts with the default file log level.
    /// </summary>
    public const bool PersistFileLogLevel = false;
}
