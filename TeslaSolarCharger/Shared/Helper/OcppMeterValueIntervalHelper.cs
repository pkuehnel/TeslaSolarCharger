namespace TeslaSolarCharger.Shared.Helper;

/// <summary>
/// TSC asks OCPP charging stations for meter values every five seconds. Some (e.g. Easee) reject that and only accept
/// a longer MeterValueSampleInterval. Their measured power then lags behind, so power changes have to wait longer.
/// </summary>
public static class OcppMeterValueIntervalHelper
{
    /// <summary>The MeterValueSampleInterval asked for first on every connect.</summary>
    public const int DefaultMeterValueSampleIntervalSeconds = 5;

    /// <summary>Step by which the interval is raised each time a charging station rejects it.</summary>
    public const int MeterValueSampleIntervalStepSeconds = 5;

    /// <summary>
    /// How many meter value intervals a power change has to wait at least. The station needs up to one interval to
    /// report the new power, and the value has to settle and be picked up by the next control cycle.
    /// </summary>
    public const decimal SkipPowerChangesFactor = 3.5m;

    /// <summary>Lowest allowed value of the maximum meter value interval setting (the previously fixed 60 s).</summary>
    public const int MinMaxMeterValueIntervalSeconds = 60;

    /// <summary>
    /// Highest allowed value of the maximum meter value interval setting. 3.5 x 300 s are 17.5 minutes between two
    /// power changes; following solar power any slower than that is pointless.
    /// </summary>
    public const int MaxMaxMeterValueIntervalSeconds = 300;

    /// <summary>
    /// The minimum time between power changes a charging station with the given MeterValueSampleInterval requires, or
    /// null if it has no requirement. Stations using the default of five seconds keep whatever the user configured, as
    /// before.
    /// </summary>
    public static int? MinimumSkipPowerChangesSeconds(int? meterValueSampleIntervalSeconds)
    {
        if (meterValueSampleIntervalSeconds is not > DefaultMeterValueSampleIntervalSeconds)
        {
            return null;
        }

        return (int)Math.Ceiling(SkipPowerChangesFactor * meterValueSampleIntervalSeconds.Value);
    }

    /// <summary>The configured minimum time between power changes, raised to what the slowest charging station requires.</summary>
    public static int EffectiveSkipPowerChangesSeconds(int configuredSeconds, int? slowestMeterValueSampleIntervalSeconds)
    {
        var minimum = MinimumSkipPowerChangesSeconds(slowestMeterValueSampleIntervalSeconds);
        return minimum > configuredSeconds ? minimum.Value : configuredSeconds;
    }
}
