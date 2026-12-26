using MudBlazor;

namespace TeslaSolarCharger.Shared.Resources.Contracts;

public interface IConstants
{
    string CarStateKey { get; }
    string CarConfigurationKey { get; }
    int MinSocLimit { get; }
    int DefaultOverage { get; }

    string InstallationIdKey { get; }
    string FleetApiTokenMissingScopes { get; }
    string NextAllowedTeslaApiRequest { get; }
    string BackupZipBaseFileName { get; }
    TimeSpan MaxTokenRequestWaitTime { get; }
    TimeSpan MinTokenRestLifetime { get; }
    int MaxTokenUnauthorizedCount { get; }
    TimeSpan StartupDelay { get; }
    TimeSpan StartupRetryInterval { get; }
    string CarConfigurationsConverted { get; }
    string BleBaseUrlConverted { get; }
    string DefaultMargin { get; }
    Margin InputMargin { get; }
    string HandledChargesCarIdsConverted { get; }
    string HandledChargesConverted { get; }
    string GridPoleIcon { get; }
    int ChargingDetailsAddTriggerEveryXSeconds { get; }
    TimeSpan MaxMeterValueGapForEnergyCalculation { get; }
    string ChargingDetailsSolarPowerShareFixed { get; }
    string SolarValuesConverted { get; }
    string ChargeStartRequestUrl { get; }
    string ChargeStopRequestUrl { get; }
    string SetChargingAmpsRequestUrl { get; }
    string SetChargeLimitRequestUrl { get; }
    string WakeUpRequestUrl { get; }
    string FleetApiTestRequestUrl { get; }
    string VehicleRequestUrl { get; }
    string VehicleDataRequestUrl { get; }
    string TeslaTokenEncryptionKeyKey { get; }
    string FleetApiTokenUnauthorizedKey { get; }
    string FleetApiTokenExpirationTimeKey { get; }
    string FleetApiTokenStateKey { get; }
    string BackendTokenStateKey { get; }
    string IsBaseAppLicensedKey { get; }
    string IsFleetApiLicensedKey { get; }
    string SetupCacheKey { get; }
    int FleetTelemetryReconfigurationBufferHours { get; }
    string HomeDetectionViaConvertedKey { get; }
    int WeatherDateRefreshIntervallHours { get; }
    string MeterValueEstimatesCreated { get; }
    /// <summary>Key of the point in time up to which home battery SoC runs were turned into usable energy samples.</summary>
    string HomeBatteryUsableEnergyLearnedUntil { get; }
    int MeterValueDatabaseSaveIntervalMinutes { get; }
    int WeatherPredictionInFutureDays { get; }
    string OcppChargePointConnectorIdDelimiter { get; }
    string DefaultIdTag { get; }
    int HomeBatteryMinSocRefreshIntervalMinutes { get; }
    int HomeBatteryModeJobIntervalSeconds { get; }
    string SunriseIcon { get; }
    string SunsetIcon { get; }
    string UnknownCarName { get; }
    string SolarPowerIcon { get; }
    string HomeBatteryIcon { get; }
    string HomePowerIcon { get; }
    string EvPowerIcon { get; }
    int CarCapabilityMaxCurrentAboveMeasuredCurrent { get; }
    string TeslasAddedToAllowedCars { get; }
    int SolarHistoricValueCapacity { get; }
    DateTimeOffset FirstChargePriceTimeStamp { get; }
    int SpotPriceRefreshIntervalHours { get; }
    int ManualCarMinutesUntilForgetSoc { get; }
    int RefreshableValuesRefreshIntervalSeconds { get; }
    int SolarPowerSurplusPredictionIntervalHours { get; }
    string SmartCarTokenStatesKey { get; }
    int TokenRefreshIntervalSeconds { get; }

    string QueryParamSuccess { get; }
    string QueryParamMessage { get; }
    string QueryParamWarning { get; }
    string QueryParamError { get; }
    string QueryParamVin { get; }
    string QueryParamSmartCarAdded { get; }
    string QueryParamTeslaConnected { get; }

    /// <summary>Where the base licence and the per-car subscriptions are booked.</summary>
    string SubscriptionsUrl { get; }

    /// <summary>
    /// Tesla's page that adds the solar4car.com virtual key to the car currently selected in the Tesla app.
    /// </summary>
    string TeslaVirtualKeyPairingUrl { get; }
}
