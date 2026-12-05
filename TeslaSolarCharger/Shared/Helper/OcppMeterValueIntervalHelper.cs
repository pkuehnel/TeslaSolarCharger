namespace TeslaSolarCharger.Shared.Helper;

/// <summary>
/// TSC asks OCPP charging stations for meter values every five seconds. Some (e.g. Easee) reject that and only accept
/// a longer MeterValueSampleInterval. The measured power of a station lags behind by up to that interval, so power
/// changes have to wait at least three intervals of the slowest managed station.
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
    public const int SkipPowerChangesFactor = 3;

    /// <summary>Lowest allowed value of the maximum meter value interval setting (the previously fixed 60 s).</summary>
    public const int MinMaxMeterValueIntervalSeconds = 60;

    /// <summary>
    /// Highest allowed value of the maximum meter value interval setting. 3 x 300 s are 15 minutes between two
    /// power changes; following solar power any slower than that is pointless.
    /// </summary>
    public const int MaxMaxMeterValueIntervalSeconds = 300;

    /// <summary>
    /// The minimum time between power changes a charging station with the given MeterValueSampleInterval requires
    /// (15 s for the default of five seconds), or null without a managed OCPP charging station.
    /// </summary>
    public static int? MinimumSkipPowerChangesSeconds(int? meterValueSampleIntervalSeconds)
        => SkipPowerChangesFactor * meterValueSampleIntervalSeconds;

    /// <summary>The configured minimum time between power changes, raised to what the slowest charging station requires.</summary>
    public static int EffectiveSkipPowerChangesSeconds(int configuredSeconds, int? slowestMeterValueSampleIntervalSeconds)
    {
        var minimum = MinimumSkipPowerChangesSeconds(slowestMeterValueSampleIntervalSeconds);
        return minimum > configuredSeconds ? minimum.Value : configuredSeconds;
    }
}
